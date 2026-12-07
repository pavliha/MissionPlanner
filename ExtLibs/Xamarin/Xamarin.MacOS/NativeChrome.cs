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
                    Action("Close Window", "performClose:", "w")
                }),
                Submenu("Edit", new[]
                {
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
