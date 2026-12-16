#! python 2
import System
from System.Diagnostics import Process, ProcessStartInfo
import Rhino
from Rhino.Runtime import HostUtils


def clear_web_cache():
    # Splash logo download and its web cache only exist in Windows Rhino
    if not HostUtils.RunningOnWindows:
        print("Nothing to clear: this cache only exists on Windows.")
        return

    # 8 = Temporary Internet Files only (cookies, history, passwords untouched)
    psi = ProcessStartInfo("rundll32.exe", "InetCpl.cpl,ClearMyTracksByProcess 8")
    psi.UseShellExecute = False
    psi.CreateNoWindow = True

    try:
        p = Process.Start(psi)
        p.WaitForExit()
        print("Web cache cleared (exit code {0}).".format(p.ExitCode))
        p.Dispose()
    except System.Exception as ex:
        # e.g. rundll32 blocked by company policy
        print("Could not clear web cache: {0}".format(ex.Message))



if __name__ == "__main__":
  clear_web_cache()