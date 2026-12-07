using System.Threading;
using System.Threading.Tasks;

namespace MissionPlanner.Utilities
{
    public static class PollDelay
    {
        private static readonly bool raiseShortWaits =
            !System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);

        private const int WindowsTickMs = 15;

        public static Task Wait(int ms = 1)
        {
            if (raiseShortWaits && ms >= 0 && ms < WindowsTickMs)
                return Task.Run(() => Thread.Sleep(WindowsTickMs));

            return Task.Delay(ms);
        }
    }
}
