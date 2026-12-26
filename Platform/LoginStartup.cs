using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace WezTermAgentMonitor;

internal enum LoginState { Off, On, NeedsApproval, Conflict, Unavailable }

// The OS owns the registration. Loading settings and restoring defaults never write it.
internal static class LoginStartup
{
    public static LoginState Read() => Access(null);
    public static LoginState Set(bool enable) => Access(enable);

    private static LoginState Access(bool? enable)
    {
        try
        {
            if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } path)
                return WindowsLogin.Access(path, enable);
            if (OperatingSystem.IsMacOS() && Environment.ProcessPath is { } app &&
                app.EndsWith(".app/Contents/MacOS/WezTermAgentMonitor", StringComparison.Ordinal))
                return MacLogin.Access(enable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or ArgumentException or DllNotFoundException or EntryPointNotFoundException)
        {
            // A restricted account can still use every other setting.
        }
        return LoginState.Unavailable;
    }
}

[SupportedOSPlatform("windows")]
internal static class WindowsLogin
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "WezTermAgentMonitor";

    internal static LoginState Access(string executable, bool? enable, string subkey = Run)
    {
        if (!Path.IsPathFullyQualified(executable) || executable.Contains('"') ||
            !Path.GetFileName(executable).Equals(Name + ".exe", StringComparison.OrdinalIgnoreCase))
            return LoginState.Unavailable;
        var command = "\"" + executable + "\"";
        using var key = enable == true
            ? Registry.CurrentUser.CreateSubKey(subkey)
            : Registry.CurrentUser.OpenSubKey(subkey, writable: enable == false);
        if (key == null) return LoginState.Off;

        LoginState ReadEntry() => key.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            null => LoginState.Off,
            string value when value.Equals(command, StringComparison.OrdinalIgnoreCase) => LoginState.On,
            _ => LoginState.Conflict
        };
        var current = ReadEntry();
        if (enable == true && current == LoginState.Off)
        {
            if (command.Length > 260) return LoginState.Unavailable;
            key.SetValue(Name, command, RegistryValueKind.String);
        }
        else if (enable == false && current == LoginState.On) key.DeleteValue(Name, false);
        else return current;
        return ReadEntry();
    }
}

[SupportedOSPlatform("macos")]
internal static class MacLogin
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private static readonly Lazy<nint> Framework = new(() =>
        NativeLibrary.Load("/System/Library/Frameworks/ServiceManagement.framework/ServiceManagement"));

    internal static LoginState Access(bool? enable)
    {
        _ = Framework.Value;
        var service = Send(objc_getClass("SMAppService"), sel_registerName("mainAppService"));
        if (service == 0) return LoginState.Unavailable;
        LoginState ReadEntry() => Send(service, sel_registerName("status")) switch
        {
            0 => LoginState.Off,
            1 => LoginState.On,
            2 => LoginState.NeedsApproval,
            _ => LoginState.Unavailable
        };
        var state = ReadEntry();
        if (enable == true && state == LoginState.Off)
            Change(service, sel_registerName("registerAndReturnError:"), 0);
        else if (enable == false && state is LoginState.On or LoginState.NeedsApproval)
            Change(service, sel_registerName("unregisterAndReturnError:"), 0);
        else return state;
        return ReadEntry();
    }

    [DllImport(ObjC)] private static extern nint objc_getClass(string name);
    [DllImport(ObjC)] private static extern nint sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte Change(nint receiver, nint selector, nint error);
}
