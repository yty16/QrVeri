using System.Management;

namespace QrVeri.Services;

/// <summary>
/// 通过 WMI 读取视频输入设备的友好名称（如「HD Camera」）。
/// 仅 Windows 可用；失败时返回空列表，由调用方回退到通用名称。
/// </summary>
internal static class DirectShowCameraNames
{
    public static IReadOnlyList<string> GetNames()
    {
        var names = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name FROM Win32_PnPEntity WHERE (PNPClass='Camera' OR PNPClass='Image') AND Status='OK'");
            foreach (var item in searcher.Get())
            {
                if (item["Name"] is string name && !string.IsNullOrWhiteSpace(name) &&
                    !name.Contains("WIA-LAN", StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            }
        }
        catch
        {
        }
        return names;
    }
}
