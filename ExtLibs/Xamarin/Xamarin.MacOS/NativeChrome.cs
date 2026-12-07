using System;
using System.Collections.Generic;
using System.Linq;
using AppKit;
using Foundation;
using ObjCRuntime;
using Xamarin.GCSViews;

namespace Xamarin.MacOS
{
    static class NativeChrome
    {
        const double PointsPerLine = 40;
        const int ModalOk = 1;
        const int FirstAlertButton = 1000;

        static NSWindow window;

        public static void StyleWindow(NSWindow target)
        {
            window = target;
            window.Title = "Mission Planner";
            window.TitleVisibility = NSWindowTitleVisibility.Visible;
            NSApplication.SharedApplication.Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua);
            window.TitlebarAppearsTransparent = true;
            window.BackgroundColor = NSColor.FromRgba((nfloat) 0.149, (nfloat) 0.153, (nfloat) 0.157, (nfloat) 1);
        }

        public static void Install()
        {
            NSApplication.SharedApplication.MainMenu = BuildMenu();

            WinForms.NativeSetCursor = name => OnMain(() => CursorFor(name).Set());
            WinForms.NativeOpenFiles = OpenFiles;
            WinForms.NativeSaveFile = SaveFile;
            WinForms.NativeChooseFolder = ChooseFolder;
            WinForms.NativeAlert = Alert;
            WinForms.NativePopUpMenu = PopUpMenu;

            NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.ScrollWheel, OnScroll);
            NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.EventMagnify, OnMagnify);
            MissionPlanner.Comms.SerialPort.GetDeviceName += UsbProductName;
            NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.FlagsChanged, OnFlags);
            NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, OnKeyDown);
        }

        static readonly Dictionary<ushort, int> SpecialKeys = new Dictionary<ushort, int>
        {
            {36, 0x0D}, {76, 0x0D}, {48, 0x09}, {49, 0x20}, {51, 0x08}, {117, 0x2E}, {53, 0x1B},
            {123, 0x25}, {126, 0x26}, {124, 0x27}, {125, 0x28},
            {115, 0x24}, {119, 0x23}, {116, 0x21}, {121, 0x22},
            {122, 0x70}, {120, 0x71}, {99, 0x72}, {118, 0x73}, {96, 0x74}, {97, 0x75},
            {98, 0x76}, {100, 0x77}, {101, 0x78}, {109, 0x79}, {103, 0x7A}, {111, 0x7B}
        };

        const int OemMinus = 0xBD;
        const int OemPlus = 0xBB;
        const int FirstFunctionKeyCharacter = 0xF700;

        static bool Has(NSEvent e, NSEventModifierMask mask) => (e.ModifierFlags & mask) == mask;

        static readonly System.Text.RegularExpressions.Regex IoRegistryValue =
            new System.Text.RegularExpressions.Regex("\"(USB Product Name|IOCalloutDevice)\" = \"([^\"]*)\"");

        static string UsbProductName(string port)
        {
            var ioreg = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ioreg",
                "-r -c IOUSBHostDevice -l -w0") {RedirectStandardOutput = true, UseShellExecute = false});
            var output = ioreg.StandardOutput.ReadToEnd();
            ioreg.WaitForExit();

            var values = IoRegistryValue.Matches(output).Cast<System.Text.RegularExpressions.Match>()
                .Select(m => (key: m.Groups[1].Value, value: m.Groups[2].Value)).ToList();
            return values
                .Select((entry, index) => (entry, product: values.Take(index)
                    .LastOrDefault(previous => previous.key == "USB Product Name").value))
                .Where(pair => pair.entry.key == "IOCalloutDevice" && pair.entry.value == port)
                .Select(pair => pair.product)
                .FirstOrDefault() ?? "";
        }

        static NSEvent OnFlags(NSEvent e)
        {
            WinForms.SetModifiers(Has(e, NSEventModifierMask.CommandKeyMask) || Has(e, NSEventModifierMask.ControlKeyMask),
                Has(e, NSEventModifierMask.AlternateKeyMask), Has(e, NSEventModifierMask.ShiftKeyMask));
            return e;
        }

        static int? WinFormsKey(NSEvent e)
        {
            if (SpecialKeys.TryGetValue(e.KeyCode, out var special))
                return special;
            var plain = (e.CharactersIgnoringModifiers ?? "").ToUpperInvariant();
            if (plain.Length != 1)
                return null;
            var c = plain[0];
            return c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' ? c
                : c == '-' || c == '_' ? OemMinus
                : c == '=' || c == '+' ? OemPlus
                : (int?) null;
        }

        static string TypedCharacters(NSEvent e) =>
            Has(e, NSEventModifierMask.CommandKeyMask) || Has(e, NSEventModifierMask.ControlKeyMask)
                ? ""
                : new string((e.Characters ?? "")
                    .Where(c => c < FirstFunctionKeyCharacter)
                    .Select(c => c == (char) 0x7F ? '\b' : c)
                    .ToArray());

        static NSEvent OnKeyDown(NSEvent e)
        {
            if (e.Window != window || window.FirstResponder is NSText)
                return e;
            if (NSApplication.SharedApplication.MainMenu.PerformKeyEquivalent(e))
                return null;

            var key = WinFormsKey(e);
            if (key == null)
                return e;
            OnFlags(e);
            WinForms.KeyPress(key.Value, TypedCharacters(e));
            return null;
        }

        static void OnMain(Action action) => NSApplication.SharedApplication.InvokeOnMainThread(action);

        static NSMenuItem Action(string title, string selector, string key) =>
            new NSMenuItem(title, new Selector(selector), key);

        static NSMenuItem Action(string title, string selector, string key, NSEventModifierMask modifiers) =>
            new NSMenuItem(title, new Selector(selector), key) {KeyEquivalentModifierMask = modifiers};

        static NSMenuItem Screen(string title, string screen, string key) =>
            new NSMenuItem(title, key, (sender, e) => WinForms.ShowScreen(screen));

        static NSMenuItem Submenu(string title, IEnumerable<NSMenuItem> items)
        {
            var menu = new NSMenu(title);
            items.ToList().ForEach(menu.AddItem);
            return new NSMenuItem(title) {Submenu = menu};
        }

        static NSMenu BuildMenu()
        {
            var windowMenu = Submenu("Window", new[]
            {
                Action("Minimize", "performMiniaturize:", "m"),
                Action("Zoom", "performZoom:", ""),
                NSMenuItem.SeparatorItem,
                Action("Bring All to Front", "arrangeInFront:", "")
            });

            var menus = new[]
            {
                Submenu("Mission Planner", new[]
                {
                    Action("About Mission Planner", "orderFrontStandardAboutPanel:", ""),
                    NSMenuItem.SeparatorItem,
                    Screen("Settings…", "SWConfig", ","),
                    NSMenuItem.SeparatorItem,
                    Action("Hide Mission Planner", "hide:", "h"),
                    Action("Hide Others", "hideOtherApplications:", "h",
                        NSEventModifierMask.CommandKeyMask | NSEventModifierMask.AlternateKeyMask),
                    Action("Show All", "unhideAllApplications:", ""),
                    NSMenuItem.SeparatorItem,
                    Action("Quit Mission Planner", "terminate:", "q")
                }),
                Submenu("File", new[]
                {
                    new NSMenuItem("Close Window", "w", (sender, e) =>
                    {
                        if (!WinForms.CloseTopForm())
                            window.PerformClose(sender as NSObject);
                    })
                }),
                Submenu("Edit", new[]
                {
                    Action("Undo", "undo:", "z"),
                    Action("Redo", "redo:", "z",
                        NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask),
                    NSMenuItem.SeparatorItem,
                    Action("Cut", "cut:", "x"),
                    Action("Copy", "copy:", "c"),
                    Action("Paste", "paste:", "v"),
                    Action("Select All", "selectAll:", "a")
                }),
                Submenu("View", new[]
                {
                    Screen("Flight Data", "FlightData", "1"),
                    Screen("Flight Plan", "FlightPlanner", "2"),
                    Screen("Setup", "HWConfig", "3"),
                    Screen("Config", "SWConfig", "4"),
                    Screen("Simulation", "Simulation", "5"),
                    NSMenuItem.SeparatorItem,
                    Action("Enter Full Screen", "toggleFullScreen:", "f",
                        NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask)
                }),
                windowMenu,
                Submenu("Help", new[]
                {
                    Screen("Mission Planner Help", "Help", "?")
                })
            };

            var bar = new NSMenu();
            menus.ToList().ForEach(bar.AddItem);
            NSApplication.SharedApplication.WindowsMenu = windowMenu.Submenu;
            return bar;
        }

        static NSCursor CursorFor(string name)
        {
            switch (name)
            {
                case "IBeam": return NSCursor.IBeamCursor;
                case "Hand": return NSCursor.PointingHandCursor;
                case "Cross": return NSCursor.CrosshairCursor;
                case "SizeWE":
                case "VSplit": return NSCursor.ResizeLeftRightCursor;
                case "SizeNS":
                case "HSplit": return NSCursor.ResizeUpDownCursor;
                case "SizeAll": return NSCursor.OpenHandCursor;
                case "No": return NSCursor.OperationNotAllowedCursor;
                default: return NSCursor.ArrowCursor;
            }
        }

        static T OnMain<T>(Func<T> function)
        {
            var result = default(T);
            OnMain(() => { result = function(); });
            return result;
        }

        static void Prepare(NSSavePanel panel, string title, string directory, string[] extensions)
        {
            if (!string.IsNullOrEmpty(title))
                panel.Message = title;
            if (!string.IsNullOrEmpty(directory))
                panel.DirectoryUrl = NSUrl.FromFilename(directory);
            if (extensions != null)
                panel.AllowedFileTypes = extensions;
        }

        static string[] OpenFiles(string title, string directory, string[] extensions, bool multiple) =>
            OnMain(() =>
            {
                var panel = NSOpenPanel.OpenPanel;
                panel.CanChooseFiles = true;
                panel.CanChooseDirectories = false;
                panel.AllowsMultipleSelection = multiple;
                Prepare(panel, title, directory, extensions);
                return panel.RunModal() == ModalOk ? panel.Urls.Select(url => url.Path).ToArray() : null;
            });

        static string SaveFile(string title, string directory, string name, string[] extensions) =>
            OnMain(() =>
            {
                var panel = NSSavePanel.SavePanel;
                panel.CanCreateDirectories = true;
                panel.AllowsOtherFileTypes = true;
                panel.NameFieldStringValue = System.IO.Path.GetFileName(name ?? "");
                Prepare(panel, title, directory, extensions);
                return panel.RunModal() == ModalOk ? panel.Url.Path : null;
            });

        static string ChooseFolder(string title, string directory) =>
            OnMain(() =>
            {
                var panel = NSOpenPanel.OpenPanel;
                panel.CanChooseFiles = false;
                panel.CanChooseDirectories = true;
                panel.CanCreateDirectories = true;
                panel.AllowsMultipleSelection = false;
                Prepare(panel, title, directory, null);
                return panel.RunModal() == ModalOk ? panel.Url.Path : null;
            });

        static int Alert(string text, string caption, string[] buttons, bool critical) =>
            OnMain(() =>
            {
                var alert = new NSAlert
                {
                    MessageText = string.IsNullOrEmpty(caption) ? "Mission Planner" : caption,
                    InformativeText = text,
                    AlertStyle = critical ? NSAlertStyle.Critical : NSAlertStyle.Informational
                };
                buttons.ToList().ForEach(button => alert.AddButton(button));
                return (int) alert.RunSheetModal(window) - FirstAlertButton;
            });

        static NSMenu MenuFor(NativeMenuItem[] items, Action<NativeMenuItem> choose)
        {
            var menu = new NSMenu {AutoEnablesItems = false};
            items.Select(item => item.Separator
                    ? NSMenuItem.SeparatorItem
                    : item.Children.Length > 0
                        ? new NSMenuItem(item.Text) {Enabled = item.Enabled, Submenu = MenuFor(item.Children, choose)}
                        : new NSMenuItem(item.Text, (sender, e) => choose(item))
                        {
                            Enabled = item.Enabled,
                            State = item.Checked ? NSCellStateValue.On : NSCellStateValue.Off
                        })
                .ToList()
                .ForEach(menu.AddItem);
            return menu;
        }

        static NativeMenuItem PopUpMenu(NativeMenuItem[] items, double x, double y) =>
            OnMain(() =>
            {
                var chosen = new NativeMenuItem[1];
                var view = window.ContentView;
                MenuFor(items, item => chosen[0] = item)
                    .PopUpMenu(null, new CoreGraphics.CGPoint(x, view.Frame.Height - y), view);
                return chosen[0];
            });

        static double PointerX(NSEvent e) => e.LocationInWindow.X;

        static double PointerY(NSEvent e) => window.ContentView.Frame.Height - e.LocationInWindow.Y;

        static NSEvent OnScroll(NSEvent e)
        {
            if (e.Window != window)
                return e;

            var points = e.HasPreciseScrollingDeltas ? e.ScrollingDeltaY : e.ScrollingDeltaY * PointsPerLine;
            WinForms.Scroll(PointerX(e), PointerY(e), points);
            return e;
        }

        static NSEvent OnMagnify(NSEvent e)
        {
            if (e.Window != window)
                return e;

            if (e.Phase == NSEventPhase.Began)
                WinForms.MagnifyBegin(PointerX(e), PointerY(e));
            else if (e.Phase == NSEventPhase.Changed)
                WinForms.Magnify(PointerX(e), PointerY(e), e.Magnification);
            else
                WinForms.MagnifyEnd(PointerX(e), PointerY(e));
            return e;
        }
    }
}
