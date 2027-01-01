"""Checks that need no Box desktop: permission rules, file handling, layouts and, with --ui, the real windows.

    python tests/check.py          rules only (also run by the GitHub build)
    python tests/check.py --ui     also the Allow/Deny popup, mini player and start screen, which flash up briefly
"""
import glob, os, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
net = os.path.join(os.environ["WINDIR"], r"Microsoft.NET\Framework64\v4.0.30319")
out = os.path.join(tempfile.mkdtemp(), "check.exe")
command = [os.path.join(net, "csc.exe"), "/nologo", "/main:Checks", "/out:" + out, "/lib:" + net + "\\WPF"]
command += ["/r:%s.dll" % r for r in ("PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml", "System.Windows.Forms",
            "System.Drawing", "System.Core", "System.Security", "Microsoft.CSharp", "System.Web.Extensions", "UIAutomationClient", "UIAutomationTypes")]
WINRT = ["/r:System.Runtime.dll", "/r:System.Runtime.WindowsRuntime.dll"] + ["/r:" + os.path.join(os.environ["WINDIR"], r"System32\WinMetadata", "Windows.%s.winmd" % n)
         for n in ("Foundation", "Graphics", "Media", "Globalization")]
command += WINRT
command += ["/resource:%s,%s" % (f, os.path.basename(f)) for f in glob.glob(os.path.join(ROOT, "assets", "*.txt")) + [os.path.join(ROOT, "assets", "done.wav")]]
command += glob.glob(os.path.join(ROOT, "*.cs")) + [os.path.join(HERE, "Checks.cs")]
subprocess.run(command, check=True)
sys.exit(subprocess.run([out] + sys.argv[1:], timeout=120).returncode)
