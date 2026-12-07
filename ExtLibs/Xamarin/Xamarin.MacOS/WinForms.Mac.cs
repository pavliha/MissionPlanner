using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AppKit;
using CoreGraphics;
using Foundation;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.ArduPilot;
using MissionPlanner.Comms;
using MissionPlanner.Utilities;
using SkiaSharp;
using SkiaSharp.Views.Mac;
using Rectangle = System.Drawing.Rectangle;

namespace Xamarin.GCSViews
{
    public partial class WinForms
    {
        const double FramesPerSecond = 30;
        const double MinimumFieldHeight = 22;

        static HostView view;
        static NSTextField field;

        public static void Exit() => Application.Exit();

        public static NSView Start(NSWindow window)
        {
            Hwnd.PaintScale = (float) window.BackingScaleFactor;
            GMap.NET.WindowsForms.GMapControl.DisplayScale = Hwnd.PaintScale;
            MainV2.speechEngine = Test.Speech;
            RestoreFiles();
            FileDialog.CustomDirectory = Settings.GetUserDataDirectory();
            HookPorts();

            view = new HostView(window.ContentLayoutRect) {AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable};
            field = new NSTextField(CGRect.Empty) {Hidden = true};
            view.AddSubview(field);
            window.AcceptsMouseMovedEvents = true;

            ResizeToView();
            StartThreads();
            XplatUIMine.GetInstance().Keyboard = new TextField();
            StartDebugApi();
            HookNative();
            return view;
        }

        static Task<T> OnMainThread<T>(Func<T> function)
        {
            var result = new TaskCompletionSource<T>();
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    result.SetResult(function());
                }
                catch (Exception ex)
                {
                    result.SetException(ex);
                }
            });
            return result.Task;
        }

        static void HookPorts()
        {
            SerialPort.DefaultType = PortFor;
            SerialPort.GetCustomPorts = () => UsbDevices().Select(device => device.board).ToList();
            MissionPlanner.GCSViews.ConfigurationView.ConfigFirmwareManifest.ExtraDeviceInfo = UsbDevices;
            MissionPlanner.GCSViews.ConfigurationView.ConfigFirmware.ExtraDeviceInfo = UsbDevices;
        }

        static List<DeviceInfo> UsbDevices() => Task.Run(() => Test.UsbDevices.GetDeviceInfoList()).Result;

        static ICommsSerial PortFor(SerialPort self, string name, int baud)
        {
            if (string.IsNullOrEmpty(name))
                return self._baseport;

            var usb = UsbDevices().Where(device => device.board == name).ToList();
            if (usb.Count > 0)
                return Task.Run(() => Test.UsbDevices.GetUSB(usb[0])).Result;

            return baud > 0 ? new MonoSerialPort(name, baud) : new MonoSerialPort(name);
        }

        static readonly (string name, Func<string> content)[] StagedFiles =
        {
            ("airports.csv", () => files.airports),
            ("BurntKermit.mpsystheme", () => files.BurntKermit),
            ("HighContrast.mpsystheme", () => files.HighContrast),
            ("ParameterMetaData.xml", () => files.ParameterMetaDataBackup),
            ("camerasBuiltin.xml", () => files.camerasBuiltin),
            ("checklistDefault.xml", () => files.checklistDefault),
            ("mavcmd.xml", () => files.mavcmd)
        };

        static readonly string[] Graphs = {"ekf3Graphs", "ekfGraphs", "mavgraphs", "mavgraphs2", "mavgraphsMP"};

        static void RestoreFiles()
        {
            try
            {
                var data = Settings.GetUserDataDirectory();
                Directory.CreateDirectory(Path.Combine(data, "NoFly"));
                StagedFiles.ToList().ForEach(file => File.WriteAllText(Path.Combine(data, file.name), file.content()));

                var graphs = Path.Combine(Settings.GetRunningDirectory(), "graphs");
                Directory.CreateDirectory(graphs);
                Graphs.ToList().ForEach(name =>
                    File.WriteAllText(Path.Combine(graphs, name + ".xml"), files.ResourceManager.GetString(name)));
            }
            catch (Exception ex)
            {
                Console.WriteLine("Failed to stage files " + ex);
            }
        }

        public static void ResizeToView()
        {
            var width = (int) view.Bounds.Width;
            var height = (int) view.Bounds.Height;
            if (width <= 0 || height <= 0)
                return;

            Screen.PrimaryScreen.Bounds = new Rectangle(0, 0, width, height);
            Screen.PrimaryScreen.WorkingArea = new Rectangle(0, 0, width, height);
            var pos = new XplatUIMine.tagWINDOWPOS
                {cx = width, cy = height + XplatUIMine.GetInstance().CaptionHeight, flags = 0x2, x = 0, y = 0};
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(XplatUIMine.tagWINDOWPOS)));
            Marshal.StructureToPtr(pos, ptr, true);
            XplatUIMine.GetInstance().SendMessage(IntPtr.Zero, Msg.WM_WINDOWPOSCHANGED, IntPtr.Zero, ptr);
            Marshal.FreeHGlobal(ptr);
            XplatUIMine.PaintPending = true;
        }

        static void StartThreads()
        {
            new Thread(() =>
            {
                MissionPlanner.Program.Main(new string[0]);
                NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                    NSApplication.SharedApplication.Terminate(null));
            }) {Name = "WinForms"}.Start();

            NSTimer.CreateRepeatingScheduledTimer(1 / FramesPerSecond, _ =>
            {
                lock (XplatUIMine.paintlock)
                {
                    if (!XplatUIMine.PaintPending)
                        return;
                    view.NeedsDisplay = true;
                    XplatUIMine.PaintPending = false;
                }
            });
        }

        static void Send(Msg message, MsgButtons buttons, CGPoint at)
        {
            XplatUI.driver.SendMessage(IntPtr.Zero, message, new IntPtr((int) buttons),
                (IntPtr) (((int) Math.Max(0, at.Y) << 16) | ((int) Math.Max(0, at.X) & 0xffff)));
            XplatUIMine.PaintPending = true;
        }

        class HostView : SKCanvasView
        {
            public HostView(CGRect frame) : base(frame)
            {
                PaintSurface += Paint;
                AddTrackingArea(new NSTrackingArea(CGRect.Empty,
                    NSTrackingAreaOptions.MouseMoved | NSTrackingAreaOptions.MouseEnteredAndExited |
                    NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null));
            }

            public override bool AcceptsFirstResponder() => true;

            public override bool AcceptsFirstMouse(NSEvent theEvent) => true;

            public override void SetFrameSize(CGSize newSize)
            {
                base.SetFrameSize(newSize);
                ResizeToView();
            }

            CGPoint At(NSEvent e)
            {
                var local = ConvertPointFromView(e.LocationInWindow, null);
                return new CGPoint(local.X, Bounds.Height - local.Y);
            }

            public override void MouseDown(NSEvent e) =>
                Send(e.ClickCount % 2 == 0 ? Msg.WM_LBUTTONDBLCLK : Msg.WM_LBUTTONDOWN, MsgButtons.MK_LBUTTON, At(e));

            public override void MouseUp(NSEvent e) => Send(Msg.WM_LBUTTONUP, MsgButtons.MK_LBUTTON, At(e));

            public override void MouseDragged(NSEvent e) => Send(Msg.WM_MOUSEMOVE, MsgButtons.MK_LBUTTON, At(e));

            public override void RightMouseDown(NSEvent e) => Send(Msg.WM_RBUTTONDOWN, MsgButtons.MK_RBUTTON, At(e));

            public override void RightMouseUp(NSEvent e) => Send(Msg.WM_RBUTTONUP, MsgButtons.MK_RBUTTON, At(e));

            public override void RightMouseDragged(NSEvent e) => Send(Msg.WM_MOUSEMOVE, MsgButtons.MK_RBUTTON, At(e));

            public override void MouseMoved(NSEvent e) => Send(Msg.WM_MOUSEMOVE, 0, At(e));

            public override void MouseEntered(NSEvent e) => Send(Msg.WM_MOUSEMOVE, 0, At(e));

            public override void MouseExited(NSEvent e) => Send(Msg.WM_MOUSEMOVE, 0, At(e));

            void Paint(object sender, SKPaintSurfaceEventArgs e)
            {
                try
                {
                    var canvas = e.Surface.Canvas;
                    canvas.Clear(SKColors.Gray);
                    canvas.Scale((float) (e.Info.Width / Bounds.Width), (float) (e.Info.Height / Bounds.Height));
                    DrawForms(canvas);
                    canvas.Flush();
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex);
                }
            }
        }

        class TextField : KeyboardXplat
        {
            IntPtr focus;
            IntPtr shownFor;

            public TextField()
            {
                field.EditingEnded += (sender, e) => Commit();
            }

            public void FocusIn(IntPtr focusWindow)
            {
                shownFor = IntPtr.Zero;
                focus = focusWindow;
            }

            public void FocusOut(IntPtr focusWindow)
            {
            }

            public void SetCaretPos(CaretStruct caret, IntPtr handle, int x, int y) =>
                NSApplication.SharedApplication.BeginInvokeOnMainThread(() => Show(handle));

            void Show(IntPtr handle)
            {
                var target = Control.FromHandle(focus);
                var under = Control.FromHandle(handle);
                if (shownFor == handle || target == null || under == null ||
                    under != target && !target.Contains(under) ||
                    target is ComboBox combo && combo.DropDownStyle == ComboBoxStyle.DropDownList ||
                    !under.ClientRectangle.Contains(target.PointToClient(Control.MousePosition)))
                    return;

                var area = under.RectangleToScreen(under.ClientRectangle);
                var height = Math.Max(area.Height, MinimumFieldHeight);
                var top = area.Y - (height - area.Height) / 2;
                field.StringValue = target.Text ?? "";
                field.Frame = new CGRect(area.X, view.Bounds.Height - top - height, area.Width, height);
                field.Hidden = false;
                field.Window.MakeFirstResponder(field);
                shownFor = handle;
            }

            void Commit()
            {
                var target = Control.FromHandle(focus);
                var text = field.StringValue;
                target?.BeginInvokeIfRequired(() => { target.Text = text; });
                field.Hidden = true;
                shownFor = IntPtr.Zero;
                field.Window?.MakeFirstResponder(view);
                XplatUIMine.PaintPending = true;
            }
        }
    }
}
