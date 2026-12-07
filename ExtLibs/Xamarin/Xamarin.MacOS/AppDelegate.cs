using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AppKit;
using Foundation;
using MissionPlanner.ArduPilot;
using MissionPlanner.Comms;
using MissionPlanner.Utilities;
using Xamarin.GCSViews;

namespace Xamarin.MacOS
{
    [Register("AppDelegate")]
    public class AppDelegate : NSApplicationDelegate
    {
        NSWindow mainWindow;

        public override void DidFinishLaunching(NSNotification notification)
        {
            var style = NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable | NSWindowStyle.Titled;
            mainWindow = new NSWindow(new CoreGraphics.CGRect(200, 200, 1024, 768), style, NSBackingStore.Buffered, false);
            NativeChrome.StyleWindow(mainWindow);
            mainWindow.CollectionBehavior = NSWindowCollectionBehavior.FullScreenPrimary;
            mainWindow.FrameAutosaveName = "MainWindow";
            mainWindow.WillClose += (sender, e) => WinForms.Exit();

            Test.BlueToothDevice = new BTDevice();
            Test.UsbDevices = new USBDevices();
            Test.Radio = new Radio();
            Test.GPS = new GPS();
            Test.SystemInfo = new SystemInfo();
            Test.Speech = new OSXSpeech();
            MissionPlanner.MainV2.OSX = true;
            new System.Drawing.android.android();

            mainWindow.ContentView = WinForms.Start(mainWindow);
            mainWindow.MakeKeyAndOrderFront(this);
            NativeChrome.Install();
        }

        public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => true;

        public override void OpenFiles(NSApplication sender, string[] filenames)
        {
            filenames.ToList().ForEach(WinForms.OpenFile);
            sender.ReplyToOpenOrPrint(NSApplicationDelegateReply.Success);
        }

        public class Radio : IRadio
        {
            public void Toggle()
            {
            }
        }

        public class BTDevice : IBlueToothDevice
        {
            public Task<List<DeviceInfo>> GetDeviceInfoList() => Task.FromResult(new List<DeviceInfo>());

            public Task<ICommsSerial> GetBT(DeviceInfo first) => throw new NotImplementedException();
        }

        public class USBDevices : IUSBDevices
        {
            static readonly Regex UsbEntry =
                new Regex(@"-o\s+([\w\s]+@.{4}).*\n.*idProduct""\s+=\s+(.*)\n.*\n.*idVendor""\s+=\s+(.*)");

            public event EventHandler<DeviceInfo> USBEvent;

            public DeviceInfo GetDeviceInfo(object devicein) => throw new NotImplementedException();

            public void USBEventCallBack(object usbDeviceReceiver, object device) => throw new NotImplementedException();

            static IEnumerable<(string name, string location, int pid, int vid)> Entries() =>
                UsbEntry.Matches(Run("ioreg", "-p IOUSB -w0 -l")).Cast<Match>()
                    .Select(match => (name: match.Groups[1].Value, location: match.Groups[1].Value.Split('@').Last(),
                        pid: int.Parse(match.Groups[2].Value), vid: int.Parse(match.Groups[3].Value)));

            static string[] Devices() => Directory.GetFiles("/dev", "tty.*");

            public Task<ICommsSerial> GetUSB(DeviceInfo di) =>
                Task.FromResult<ICommsSerial>(Entries()
                    .Where(entry => entry.name == di.board)
                    .SelectMany(entry => Devices().Where(dev => dev.ToLower().Contains(entry.location.ToLower())))
                    .Select(dev => new SerialPort(dev))
                    .FirstOrDefault());

            public Task<List<DeviceInfo>> GetDeviceInfoList() =>
                Task.FromResult(Entries()
                    .SelectMany(entry => Devices()
                        .Where(dev => dev.ToLower().Contains(entry.location.ToLower()))
                        .Select(dev => new DeviceInfo
                        {
                            board = entry.name,
                            description = entry.name,
                            hardwareid = string.Format("USB\\VID_{0:X4}&PID_{1:X4}&", entry.vid, entry.pid),
                            name = entry.name
                        }))
                    .ToList());

            static string Run(string command, string arguments)
            {
                var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(command, arguments)
                    {RedirectStandardOutput = true, UseShellExecute = false});
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return string.Join("\n", output.Split('\n')
                    .Where(line => Regex.IsMatch(line, "@|idVendor|idProduct|bcdDevice")));
            }
        }
    }

    public class OSXSpeech : ISpeech
    {
        readonly NSSpeechSynthesizer speechSynthesizer = new NSSpeechSynthesizer();

        public bool speechEnable { get; set; }
        public bool IsReady { get; set; } = true;

        public void SpeakAsync(string text)
        {
            if (speechEnable)
                NSApplication.SharedApplication.BeginInvokeOnMainThread(() => speechSynthesizer.StartSpeakingString(text));
        }

        public void SpeakAsyncCancelAll() =>
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => speechSynthesizer.StopSpeaking());
    }
}
