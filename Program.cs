using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

[assembly: AssemblyTitle("Claude Dedicated Environment")]
[assembly: AssemblyDescription("Independent Claude workspace for Windows")]
[assembly: AssemblyProduct("Claude Dedicated Environment")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ClaudeEnvironment
{
    internal static class Program
    {
        internal static readonly string Root = Path.Combine(
#if QA
            AppDomain.CurrentDomain.BaseDirectory, "TestData"
#else
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeEnvironment"
#endif
        );

        internal static byte[] Resource(string name)
        {
            using (Stream src = typeof(Program).Assembly.GetManifestResourceStream(name))
            using (var dest = new MemoryStream()) {
                if (src == null) throw new FileNotFoundException(name);
                src.CopyTo(dest);
                return dest.ToArray();
            }
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.WinForms") return null;
            return Assembly.Load(Resource(name + ".dll"));
        }

        [STAThread]
        private static void Main()
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            var us = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = us;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = us;
            Thread.CurrentThread.CurrentCulture = us;
            Thread.CurrentThread.CurrentUICulture = us;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try {
                Directory.CreateDirectory(Root);
                string folder = Path.Combine(Root, "Runtime", "1.0.3179.45-x64");
                Directory.CreateDirectory(folder);
                string loader = Path.Combine(folder, "WebView2Loader.dll");
                byte[] bytes = Resource("WebView2Loader.dll");
                using (var gate = new Mutex(false, @"Local\ClaudeEnvironment.Loader.v1")) {
                    try { gate.WaitOne(); } catch (AbandonedMutexException) { }
                    try {
                        if (!File.Exists(loader) || !File.ReadAllBytes(loader).SequenceEqual(bytes))
                            File.WriteAllBytes(loader, bytes);
                    } finally { gate.ReleaseMutex(); }
                }
                using (var guard = new FileStream(loader, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (!File.ReadAllBytes(loader).SequenceEqual(bytes)) throw new IOException("The embedded WebView2 loader did not match.");
                    RunDesktop(folder);
                }
            } catch (Exception ex) { Error(ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunDesktop(string folder)
        {
            CoreWebView2Environment.SetLoaderDllFolderPath(folder);
            CoreWebView2Environment.GetAvailableBrowserVersionString();
            using (var instance = new Mutex(false, @"Local\ClaudeEnvironment." + (Path.GetFileName(Application.ExecutablePath)))) {
                bool acquired;
                try { acquired = instance.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) {
                    MessageBox.Show("This workspace is already open.", "Claude Dedicated Environment");
                    return;
                }
                try { using (var win = new Workspace()) Application.Run(win); }
                finally { instance.ReleaseMutex(); }
            }
        }

        internal static void Error(Exception ex)
        {
#if QA
            File.AppendAllText(Path.Combine(Root, "errors.txt"), ex.ToString() + Environment.NewLine);
            Environment.ExitCode = 1;
#else
            MessageBox.Show("Could not start the workspace. Check the Microsoft Edge WebView2 Runtime and write access to your local application data folder.", "Claude Dedicated Environment", MessageBoxButtons.OK, MessageBoxIcon.Error);
#endif
        }
    }
}
