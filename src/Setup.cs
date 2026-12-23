using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace LilClaude
{
    // What setup.cmd asks for after copying the program: a Start menu shortcut and an entry in
    // Settings > Apps, both for this user only. uninstall.cmd removes the same two.
    static class Setup
    {
        public static void Register()
        {
            string exe = Assembly.GetExecutingAssembly().Location, folder = Path.GetDirectoryName(exe);
            string menu = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable("APPDATA"), @"Microsoft\Windows\Start Menu\Programs")).FullName;

            Type type = Type.GetTypeFromProgID("WScript.Shell"); object shell = Activator.CreateInstance(type);
            object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Path.Combine(menu, "lilclaude.lnk") });
            Action<string, object> set = (name, value) => link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new[] { value });
            set("TargetPath", exe); set("WorkingDirectory", folder); set("Description", "A small see-through window for your Claude Code chat");
            link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);

            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\lilclaude"))
            {
                k.SetValue("DisplayName", "lilclaude"); k.SetValue("DisplayIcon", exe); k.SetValue("DisplayVersion", typeof(Setup).Assembly.GetName().Version.ToString(3)); k.SetValue("Publisher", "dickmichigan");
                k.SetValue("URLInfoAbout", "https://github.com/dickmichigan/lilclaude"); k.SetValue("InstallLocation", folder);
                k.SetValue("UninstallString", "\"" + Path.Combine(Environment.SystemDirectory, "cmd.exe") + "\" /c \"\"" + Path.Combine(folder, "uninstall.cmd") + "\"\"");
                k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1); k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024));
            }
        }
    }
}
