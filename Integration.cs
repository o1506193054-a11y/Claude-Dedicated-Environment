using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ClaudeEnvironment
{
    // Resolve the package registered to the current user. The package family
    // includes the publisher ID, and remains the same across MSIX upgrades.
    internal static class Integration
    {
        internal const string Repo = "o1506193054-a11y/Claude-Dedicated-Environment";
        internal const string GitHub = "https://github.com/" + Repo;
        internal const string VersionName = "1.0.0";
        const string Family = "Claude_pzs8sxrjxfjjc";
        const string Store = "ms-windows-store://pdp/?productid=9P6K58THS811";
        const string Installer = "https://claude.com/download";
        const string Guide = "https://support.claude.com/en/articles/10065433-install-claude-desktop";

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern int GetPackagesByPackageFamily(string packageFamilyName, ref uint count,
            IntPtr packageFullNames, ref uint bufferLength, IntPtr buffer);

        internal static string DesktopVersion()
        {
            IntPtr names = IntPtr.Zero, data = IntPtr.Zero;
            try {
                uint count=0, length=0;
                int hr=GetPackagesByPackageFamily(Family, ref count, IntPtr.Zero, ref length, IntPtr.Zero);
                if (hr != 122 || count == 0 || count > 1024 || length > 1048576) return "";
                names=Marshal.AllocHGlobal((int)count * IntPtr.Size);
                data=Marshal.AllocHGlobal((int)length * 2);
                if (GetPackagesByPackageFamily(Family,ref count,names,ref length,data) != 0) return "";
                Version latest=null;
                for (int i=0; i<count; i++) {
                    string id=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));
                    string[] fields=id.Split('_');
                    Version v;
                    if (fields.Length >= 5 && fields[0]=="Claude" && fields[3]=="" &&
                        Version.TryParse(fields[1],out v) && (latest==null || v>latest)) latest=v;
                }
                return latest==null ? "" : latest.ToString();
            } catch (EntryPointNotFoundException) { return ""; }
            finally {
                if (names!=IntPtr.Zero) Marshal.FreeHGlobal(names);
                if (data!=IntPtr.Zero) Marshal.FreeHGlobal(data);
            }
        }

        internal static void Launch(string action)
        {
            string url;
            switch (action) {
                case "desktop":
                    if (DesktopVersion().Length==0) throw new InvalidOperationException();
                    var explorer=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                    Process.Start(new ProcessStartInfo(explorer, @"shell:AppsFolder\"+Family+"!Claude"){ UseShellExecute=true });
                    return;
                case "store": url=Store; break;
                case "guide": url=Guide; break;
                case "regions": url="https://www.anthropic.com/supported-countries"; break;
                case "installer": url=Installer; break;
                case "releases": url=GitHub + "/releases/latest"; break;
                case "source": url=GitHub; break;
                case "language": url="https://support.claude.com/en/articles/10769299-how-to-use-claude-in-your-preferred-language"; break;
                default: return;
            }
            Process.Start(new ProcessStartInfo(url){ UseShellExecute=true });
        }

        internal const string LatestUrl=GitHub+"/releases/latest";
        internal static bool TryTag(Uri address,out string tag)
        {
            tag="";
            if (address.Scheme!="https" || address.IdnHost!="github.com" || !address.IsDefaultPort || address.UserInfo!="") return false;
            string prefix="/"+Repo+"/releases/tag/";
            if (!address.AbsolutePath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
            tag=address.AbsolutePath.Substring(prefix.Length);
            return Regex.IsMatch(tag,@"^v\d{1,5}\.\d{1,5}\.\d{1,5}$");
        }
    }
}
