using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace VideoMixer.Desktop;

internal static class VirtualCameraRegistration
{
    internal const string Component = "Fluxelier.VirtualCamera.dll";
    internal const string SetupCommand = "--virtual-camera-setup";
    internal const string CameraName = "Fluxelier";
    private const string RegistryClasses = @"SOFTWARE\Classes\CLSID";
    private const string PublisherSidValue = "FluxelierPublisherSid";
    private static readonly Lazy<string?> BundledName = new(() => File.Exists(BundledComponent)
        ? InstalledName(File.ReadAllBytes(BundledComponent)) : null);

    [SupportedOSPlatformGuard("windows10.0.22000")]
    internal static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64;
    internal static string BundledComponent => Path.Combine(AppContext.BaseDirectory, Component);

    [SupportedOSPlatform("windows")]
    internal static Guid ClassId(SecurityIdentifier sid)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("Fluxelier.VirtualCamera.2/" + sid.Value));
        // The fixed first field identifies the Fluxelier class family to its native class factory.
        return new Guid(unchecked((int)0xb04c8f73), BitConverter.ToInt16(digest, 0), BitConverter.ToInt16(digest, 2), digest[4..12]);
    }

    [SupportedOSPlatform("windows")]
    internal static bool IsRegistered(SecurityIdentifier sid, bool currentComponent = false)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var entry = machine.OpenSubKey(ClassKey(sid));
        using var server = entry?.OpenSubKey("InprocServer32");
        return Equals(entry?.GetValue(PublisherSidValue), sid.Value) &&
            server?.GetValue(null) is string path && File.Exists(path) &&
            string.Equals(Path.GetDirectoryName(path), InstallDirectory, StringComparison.OrdinalIgnoreCase) &&
            (!currentComponent || string.Equals(Path.GetFileName(path), BundledName.Value, StringComparison.OrdinalIgnoreCase));
    }

    [SupportedOSPlatform("windows")]
    internal static async Task ConfigureAsync(SecurityIdentifier sid, bool install)
    {
        var appHost = Path.Combine(AppContext.BaseDirectory, "Fluxelier.exe");
        var start = new ProcessStartInfo(appHost) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory };
        start.ArgumentList.Add(SetupCommand);
        start.ArgumentList.Add(install ? "install" : "remove");
        start.ArgumentList.Add(sid.Value);
        try
        {
            using var process = await Task.Run(() => Process.Start(start)).ConfigureAwait(false) ??
                throw new InvalidOperationException("Windows could not open the Fluxelier camera setup.");
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Windows camera setup failed (code {process.ExitCode}).");
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Windows camera setup was cancelled.");
        }
    }

    internal static int Setup(string[] args)
    {
        if (!Supported || args.Length != 3 || args[1] is not ("install" or "remove")) return 2;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
            var sid = new SecurityIdentifier(args[2]);
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            if (args[1] == "remove")
            {
                using var registered = machine.OpenSubKey(ClassKey(sid));
                if (Equals(registered?.GetValue(PublisherSidValue), sid.Value))
                    machine.DeleteSubKeyTree(ClassKey(sid), throwOnMissingSubKey: false);
                return 0;
            }

            var bytes = File.ReadAllBytes(BundledComponent);
            var permissions = new DirectorySecurity();
            // Frame Server runs outside the interactive account. Only elevated administrators and System can write here.
            permissions.SetSecurityDescriptorSddlForm("O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;LS)(A;OICI;0x1200a9;;;OW)");
            new DirectoryInfo(InstallDirectory).Create(permissions);
            if ((File.GetAttributes(InstallDirectory) & FileAttributes.ReparsePoint) != 0) return 5;
            var name = InstalledName(bytes);
            var path = Path.Combine(InstallDirectory, name);
            if (!File.Exists(path))
            {
                var staging = Path.Combine(InstallDirectory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write)) file.Write(bytes);
                    try { File.Move(staging, path); }
                    catch (IOException) when (File.Exists(path)) { }
                }
                finally { File.Delete(staging); }
            }
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return 5;

            using var entry = machine.CreateSubKey(ClassKey(sid));
            entry.SetValue(PublisherSidValue, sid.Value);
            using var server = entry.CreateSubKey("InprocServer32");
            server.SetValue("ThreadingModel", "Both");
            server.SetValue("", path);
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return 1;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string ClassKey(SecurityIdentifier sid) => $@"{RegistryClasses}\{ClassId(sid):B}";
    private static string InstalledName(byte[] bytes) => "Fluxelier.VirtualCamera-" + Convert.ToHexString(SHA256.HashData(bytes)) + ".dll";
    private static string InstallDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Fluxelier Virtual Camera");
}
