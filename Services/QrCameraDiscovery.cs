using OpenCvSharp;

namespace QrVeri.Services;

public sealed record CameraDevice(int Index, string DisplayName);

public static class QrCameraDiscovery
{
    public const int MaxProbe = 8;

    public static IReadOnlyList<CameraDevice> Enumerate()
    {
        var result = new List<CameraDevice>();
        var realNames = DirectShowCameraNames.GetNames();
        for (var i = 0; i < MaxProbe; i++)
        {
            VideoCapture? capture = null;
            try
            {
                capture = new VideoCapture(i);
                if (!capture.IsOpened())
                {
                    continue;
                }

                // 优先使用系统设备真名；WMI 列表与 OpenCV 索引无法严格对应，
                // 因此只在名称数量与探测顺序匹配时才采用，否则回退到通用名称。
                var displayName = i < realNames.Count
                    ? $"{realNames[i]}（摄像头 {i}）"
                    : $"摄像头 {i}";
                result.Add(new CameraDevice(i, displayName));
            }
            catch
            {
            }
            finally
            {
                capture?.Dispose();
            }
        }
        return result;
    }
}
