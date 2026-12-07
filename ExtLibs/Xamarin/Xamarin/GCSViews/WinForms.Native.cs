using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MissionPlanner;
using System.Windows.Forms;

namespace Xamarin.GCSViews
{
    public class NativeMenuItem
    {
        public string Text;
        public bool Enabled;
        public bool Checked;
        public bool Separator;
        public NativeMenuItem[] Children;
        public object Source;
    }

    public partial class WinForms
    {
        public static Action<string> NativeSetCursor;
        public static Func<string, string, string[], bool, string[]> NativeOpenFiles;
        public static Func<string, string, string, string[], string> NativeSaveFile;
        public static Func<string, string, string> NativeChooseFolder;
        public static Func<string, string, string[], bool, int> NativeAlert;
        public static Func<NativeMenuItem[], double, double, NativeMenuItem> NativePopUpMenu;

        const int PointsPerWheelNotch = 40;
        const int WheelDelta = 120;
        const int PinchStartDistance = 1000;

        static double wheelPoints;
        static double pinchScale;

        static void HookNative()
        {
            XplatUIMine.CursorChanged = name => NativeSetCursor?.Invoke(name);
            XplatUIMine.NativeDialog = ShowNativeDialog;
            XplatUIMine.NativeContextMenu = ShowNativeContextMenu;
            MissionPlanner.MsgBox.CustomMessageBox.NativeShow = ShowNativeAlert;
        }

        static DialogResult? ShowNativeAlert(string text, string caption, MessageBoxButtons buttons,
            MessageBoxIcon icon, string yesText, string noText)
        {
            if (NativeAlert == null)
                return null;

            var choices =
                buttons == MessageBoxButtons.OKCancel ? new[] {("OK", DialogResult.OK), ("Cancel", DialogResult.Cancel)}
                : buttons == MessageBoxButtons.YesNo ? new[] {(yesText, DialogResult.Yes), (noText, DialogResult.No)}
                : buttons == MessageBoxButtons.YesNoCancel ? new[]
                    {(yesText, DialogResult.Yes), (noText, DialogResult.No), ("Cancel", DialogResult.Cancel)}
                : buttons == MessageBoxButtons.RetryCancel ? new[]
                    {("Retry", DialogResult.Retry), ("Cancel", DialogResult.Cancel)}
                : buttons == MessageBoxButtons.AbortRetryIgnore ? new[]
                    {("Abort", DialogResult.Abort), ("Retry", DialogResult.Retry), ("Ignore", DialogResult.Ignore)}
                : new[] {("OK", DialogResult.OK)};

            var critical = icon == MessageBoxIcon.Error || icon == MessageBoxIcon.Warning;
            var chosen = NativeAlert(text ?? "", caption ?? "", choices.Select(choice => choice.Item1).ToArray(),
                critical);
            return chosen >= 0 && chosen < choices.Length ? choices[chosen].Item2 : choices.Last().Item2;
        }

        static NativeMenuItem[] NativeItems(ToolStripItemCollection items) =>
            items.Cast<ToolStripItem>()
                .Where(item => item.Available)
                .Select(item => new NativeMenuItem
                {
                    Text = (item.Text ?? "").Replace("&", ""),
                    Enabled = item.Enabled,
                    Separator = item is ToolStripSeparator,
                    Checked = (item as ToolStripMenuItem)?.Checked == true,
                    Children = item is ToolStripDropDownItem parent && parent.HasDropDownItems
                        ? NativeItems(parent.DropDownItems)
                        : new NativeMenuItem[0],
                    Source = item
                })
                .ToArray();

        static bool ShowNativeContextMenu(ContextMenuStrip strip, System.Drawing.Point position)
        {
            if (NativePopUpMenu == null)
                return false;

            var chosen = NativePopUpMenu(NativeItems(strip.Items), position.X, position.Y);
            (chosen?.Source as ToolStripItem)?.PerformClick();
            XplatUIMine.PaintPending = true;
            return true;
        }

        static string[] FilterExtensions(string filter)
        {
            var extensions = (filter ?? "").Split('|')
                .Where((part, index) => index % 2 == 1)
                .SelectMany(patterns => patterns.Split(';'))
                .Select(pattern => pattern.Trim().TrimStart('*').TrimStart('.'))
                .ToArray();

            return extensions.Length == 0 || extensions.Any(extension => extension == "" || extension.Contains("*"))
                ? null
                : extensions.Distinct().ToArray();
        }

        static string fileToOpen;

        static DialogResult? ShowNativeDialog(CommonDialog dialog)
        {
            if (dialog is OpenFileDialog requested && fileToOpen != null)
            {
                XplatUIMine.SetFileNames(requested, new[] {fileToOpen});
                fileToOpen = null;
                return DialogResult.OK;
            }

            if (dialog is OpenFileDialog open && NativeOpenFiles != null)
            {
                var files = NativeOpenFiles(open.Title, open.InitialDirectory, FilterExtensions(open.Filter),
                    open.Multiselect);
                if (files == null || files.Length == 0)
                    return DialogResult.Cancel;
                XplatUIMine.SetFileNames(open, files);
                return DialogResult.OK;
            }

            if (dialog is SaveFileDialog save && NativeSaveFile != null)
            {
                var file = NativeSaveFile(save.Title, save.InitialDirectory, save.FileName,
                    FilterExtensions(save.Filter));
                if (string.IsNullOrEmpty(file))
                    return DialogResult.Cancel;
                save.FileName = file;
                return DialogResult.OK;
            }

            if (dialog is FolderBrowserDialog folder && NativeChooseFolder != null)
            {
                var path = NativeChooseFolder(folder.Description, folder.SelectedPath);
                if (string.IsNullOrEmpty(path))
                    return DialogResult.Cancel;
                folder.SelectedPath = path;
                return DialogResult.OK;
            }

            return null;
        }

        public static void SetModifiers(bool control, bool alt, bool shift) =>
            XplatUIMine.HostModifiers = (control ? Keys.Control : Keys.None) | (alt ? Keys.Alt : Keys.None) |
                                        (shift ? Keys.Shift : Keys.None);

        public static void KeyPress(int key, string characters) => XplatUIMine.SendKey((Keys) key, characters);

        const int ReadyPollMilliseconds = 500;

        static bool Ready => MainV2.instance != null && MainV2.instance.IsHandleCreated &&
                             MainV2.instance.FlightData != null && MainV2.instance.FlightPlanner != null;

        public static void OpenFile(string path) =>
            Task.Run(async () =>
            {
                while (!Ready)
                    await Task.Delay(ReadyPollMilliseconds);
                MainV2.instance.BeginInvoke((Action) (() => Open(path)));
                XplatUIMine.PaintPending = true;
            });

        static void Open(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".tlog")
            {
                Show("FlightData");
                MainV2.instance.FlightData.LoadLogFile(path);
                MainV2.instance.FlightData.BUT_playlog_Click(null, null);
            }
            else if (extension == ".bin" || extension == ".log")
            {
                var browser = new MissionPlanner.Log.LogBrowse {logfilename = path};
                MissionPlanner.Utilities.ThemeManager.ApplyThemeTo(browser);
                browser.Show(MainV2.instance);
                browser.BringToFront();
            }
            else if (extension == ".waypoints" || extension == ".plan" || extension == ".txt")
            {
                Show("FlightPlanner");
                fileToOpen = path;
                MainV2.instance.FlightPlanner.BUT_loadwpfile_Click(null, null);
            }
        }

        public static bool CloseTopForm()
        {
            var forms = Application.OpenForms.Cast<Form>().Where(form => form != MainV2.instance && form.Visible).ToList();
            if (forms.Count == 0)
                return false;
            var top = forms.Last();
            top.BeginInvoke((Action) top.Close);
            XplatUIMine.PaintPending = true;
            return true;
        }

        static ToolStripButton ScreenButton(string name) =>
            name == "FlightData" ? MainV2.instance.MenuFlightData
            : name == "FlightPlanner" ? MainV2.instance.MenuFlightPlanner
            : name == "HWConfig" ? MainV2.instance.MenuInitConfig
            : name == "SWConfig" ? MainV2.instance.MenuConfigTune
            : name == "Simulation" ? MainV2.instance.MenuSimulation
            : MainV2.instance.MenuHelp;

        static void Show(string name) => ScreenButton(name).PerformClick();

        public static void ShowScreen(string name)
        {
            if (MainV2.instance == null || !MainV2.instance.IsHandleCreated)
                return;
            MainV2.instance.BeginInvoke((Action) (() => Show(name)));
            XplatUIMine.PaintPending = true;
        }

        static IntPtr PackPoint(double x, double y) =>
            (IntPtr) (((int) Math.Max(0, y) << 16) | ((int) Math.Max(0, x) & 0xffff));

        public static void Scroll(double x, double y, double points)
        {
            XplatUI.driver.SendMessage(IntPtr.Zero, Msg.WM_MOUSEMOVE, IntPtr.Zero, PackPoint(x, y));

            wheelPoints += points;
            var notches = (int) (wheelPoints / PointsPerWheelNotch);
            if (notches == 0)
                return;

            wheelPoints -= notches * PointsPerWheelNotch;
            XplatUI.driver.SendMessage(IntPtr.Zero, Msg.WM_MOUSEWHEEL, (IntPtr) ((notches * WheelDelta) << 16),
                PackPoint(x, y));
            XplatUIMine.PaintPending = true;
        }

        public static void MagnifyBegin(double x, double y)
        {
            pinchScale = 1;
            XplatUIMine.SendGesture(XplatUIMine.GID_BEGIN, 0, (int) x, (int) y, 0);
            XplatUIMine.SendGesture(XplatUIMine.GID_ZOOM, XplatUIMine.GF_BEGIN, (int) x, (int) y, PinchStartDistance);
        }

        public static void Magnify(double x, double y, double magnification)
        {
            pinchScale *= 1 + magnification;
            XplatUIMine.SendGesture(XplatUIMine.GID_ZOOM, 0, (int) x, (int) y,
                (long) (PinchStartDistance * pinchScale));
            XplatUIMine.PaintPending = true;
        }

        public static void MagnifyEnd(double x, double y)
        {
            XplatUIMine.SendGesture(XplatUIMine.GID_ZOOM, XplatUIMine.GF_END, (int) x, (int) y,
                (long) (PinchStartDistance * pinchScale));
            XplatUIMine.SendGesture(XplatUIMine.GID_END, 0, (int) x, (int) y, 0);
        }
    }
}
