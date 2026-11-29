using OpenCvSharp;

namespace QrVeri.Services;

public sealed class QrCameraScanner : IDisposable
{
    private readonly QRCodeDetector _detector = new();
    private VideoCapture? _capture;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _disposed;
    private bool _previewOnly;

    public event Action<byte[]>? FrameUpdated;
    public event Action<string>? Decoded;
    public event Action<string>? Error;

    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    public void Start(int preferredIndex, bool previewOnly = false)
    {
        if (IsRunning || _disposed)
        {
            return;
        }

        _previewOnly = previewOnly;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => Loop(preferredIndex, token), token);
    }

    public void Stop()
    {
        var cts = _cts;
        if (cts is null)
        {
            return;
        }
        cts.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        _loop = null;
        _cts = null;
        DisposeCapture();
    }

    private void Loop(int preferredIndex, CancellationToken token)
    {
        try
        {
            if (!TryOpen(preferredIndex))
            {
                Error?.Invoke("未找到可用摄像头。请检查连接与隐私设置，或改用密码认证。");
                return;
            }

            while (!token.IsCancellationRequested)
            {
                using var frame = new Mat();
                if (_capture is null || !_capture.IsOpened() || !_capture.Read(frame) || frame.Empty())
                {
                    Thread.Sleep(120);
                    continue;
                }

                if (!_previewOnly)
                {
                    var text = _detector.DetectAndDecode(frame, out _);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        Decoded?.Invoke(text);
                        return;
                    }
                }

                if (Cv2.ImEncode(".png", frame, out var png))
                {
                    FrameUpdated?.Invoke(png);
                }
                Thread.Sleep(90);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Error?.Invoke("摄像头扫描失败：" + ex.Message);
        }
        finally
        {
            DisposeCapture();
        }
    }

    private bool TryOpen(int preferredIndex)
    {
        DisposeCapture();
        var candidates = new List<int>();
        if (preferredIndex >= 0)
        {
            candidates.Add(preferredIndex);
        }
        for (var i = 0; i <= 7; i++)
        {
            if (!candidates.Contains(i))
            {
                candidates.Add(i);
            }
        }

        foreach (var index in candidates)
        {
            try
            {
                var capture = new VideoCapture(index);
                if (capture.IsOpened())
                {
                    _capture = capture;
                    return true;
                }
                capture.Dispose();
            }
            catch
            {
            }
        }
        return false;
    }

    private void DisposeCapture()
    {
        _capture?.Dispose();
        _capture = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        Stop();
        _detector.Dispose();
        _disposed = true;
    }
}
