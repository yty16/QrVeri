using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using QrVeri.Models;
using QrVeri.Services;

namespace QrVeri.Views;

[AuthorizeProviderInfo("yty16.qrveri.auth", "码上验证", "\uE1C3")]
public partial class QrVeriAuthorizeProvider : AuthorizeProviderControlBase<QrVeriSettings>
{
    private QrCameraScanner? _scanner;
    private Bitmap? _qrBitmap;
    private Bitmap? _previewBitmap;
    private byte[]? _generatedQr;
    private Bitmap? _editPreviewBitmap;
    private bool _enrolling;
    private bool _syncingCameraControls;
    private bool _refreshingCameras;
    private bool _authorized;
    private DateTime _lastFailure = DateTime.MinValue;

    public QrVeriAuthorizeProvider()
    {
        InitializeComponent();
    }

    private void Control_OnLoaded(object sender, RoutedEventArgs e)
    {
        EditPanel.IsVisible = IsEditingMode;
        VerifyPanel.IsVisible = !IsEditingMode;
        WarningText.Text = string.Empty;
        if (IsEditingMode)
        {
            RefreshCameraList();
        }
        else
        {
            UpdateStatus();
            // CompleteAuthorize() 依赖当前焦点元素向上冒泡路由命令；
            // 扫码是自动触发的，用户可能从未点击任何控件，导致焦点为空、命令丢失。
            // 因此这里主动让本控件可聚焦并取得焦点。
            Focusable = true;
            IsTabStop = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (!_authorized && IsLoaded)
                {
                    Focus();
                }
            });
            StartVerify();
        }
    }

    private void Control_OnUnloaded(object sender, RoutedEventArgs e)
    {
        _authorized = true;
        StopScanner();
        StopEditPreview();
        SetPreview(null);
    }

    public override bool ValidateAuthorizeSettings()
    {
        StopEditPreview();
        if (!TryGetCameraIndex(out var index))
        {
            WarningText.Text = "摄像头序号需为 -1（自动探测）或 0 到 7 之间的整数。";
            return false;
        }
        Settings.CameraIndex = index;

        if (!Settings.HasCredential)
        {
            WarningText.Text = "请先生成凭证二维码或录入已有二维码。";
            return false;
        }

        WarningText.Text = string.Empty;
        return true;
    }

    private void GenerateButton_OnClick(object sender, RoutedEventArgs e)
    {
        var payload = QrCredentialService.Generate(Settings);
        _generatedQr = QrPng.Render(payload);
        SetQrImage(_generatedQr);
        SaveButton.IsEnabled = true;
        WarningText.Text = "请妥善保管二维码，产生的安全问题本插件不负任何责任。";
        UpdateStatus();
    }

    private async void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_generatedQr is null)
        {
            return;
        }

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is null)
        {
            WarningText.Text = "无法打开文件保存对话框。";
            return;
        }

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = "qrveri-credential.png",
            FileTypeChoices = new List<FilePickerFileType>
            {
                new("PNG image")
                {
                    Patterns = new List<string> { "*.png" }
                }
            }
        });

        if (file is null)
        {
            return;
        }

        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(_generatedQr);
        WarningText.Text = "二维码已保存，请妥善保管，产生的安全问题本插件不负任何责任。";
    }

    private void ImportButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (TryGetCameraIndex(out var index))
        {
            Settings.CameraIndex = index;
        }

        StopEditPreview();
        _enrolling = true;
        StartScanner();
    }

    private void ClearButton_OnClick(object sender, RoutedEventArgs e)
    {
        QrCredentialService.Clear(Settings);
        _generatedQr = null;
        SetQrImage(null);
        SaveButton.IsEnabled = false;
        WarningText.Text = string.Empty;
        UpdateStatus();
    }

    private void ScanButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_scanner?.IsRunning == true)
        {
            StopScanner();
            ScanButton.Content = "开始扫描";
        }
        else
        {
            StartVerify();
        }
    }

    private void StartVerify()
    {
        _enrolling = false;
        StartScanner();
    }

    private void StartScanner()
    {
        StopScanner();
        StatusText.Text = _enrolling ? "请把要录入的二维码对准摄像头。" : "请把凭证二维码对准摄像头。";
        ScanButton.Content = "停止扫描";
        _scanner = new QrCameraScanner();
        _scanner.FrameUpdated += png => Dispatcher.UIThread.Post(() => SetPreview(png));
        _scanner.Decoded += text => Dispatcher.UIThread.Post(() => OnDecoded(text));
        _scanner.Error += message => Dispatcher.UIThread.Post(() =>
        {
            StatusText.Text = message;
            ScanButton.Content = "开始扫描";
        });
        _scanner.Start(Settings.CameraIndex);
    }

    private void StopScanner()
    {
        _scanner?.Dispose();
        _scanner = null;
        SetPreview(null);
    }

    private void OnDecoded(string text)
    {
        if (_authorized)
        {
            return;
        }

        if (_enrolling)
        {
            StopScanner();
            ScanButton.Content = "开始扫描";
            try
            {
                QrCredentialService.Import(Settings, text, out var warning);
                WarningText.Text = warning;
                StatusText.Text = "凭证已录入，请点击窗口「确定」保存。";
                UpdateStatus();
            }
            catch (Exception ex)
            {
                StatusText.Text = "录入失败：" + ex.Message;
            }
            return;
        }

        if ((DateTime.Now - _lastFailure).TotalMilliseconds < 1200)
        {
            // 冷却期内命中：扫描循环已自行结束，稍后自动重启。
            DispatcherTimer.RunOnce(RestartVerifyIfNeeded, TimeSpan.FromMilliseconds(1200));
            return;
        }

        if (QrCredentialService.Verify(Settings, text))
        {
            StatusText.Text = "验证成功。";
            FinishAuthorize();
            return;
        }

        _lastFailure = DateTime.Now;
        StatusText.Text = "凭证不匹配，请重新扫描。";
        StopScanner();
        ScanButton.Content = "开始扫描";
        DispatcherTimer.RunOnce(RestartVerifyIfNeeded, TimeSpan.FromMilliseconds(1200));
    }

    private void RestartVerifyIfNeeded()
    {
        if (_authorized || IsEditingMode || !IsLoaded)
        {
            return;
        }
        StartVerify();
    }

    private void FinishAuthorize()
    {
        if (_authorized)
        {
            return;
        }
        _authorized = true;

        // 正常路径：执行主程序内置的完成认证命令。
        try
        {
            CompleteAuthorize();
        }
        catch
        {
        }

        // 兜底：该命令从 CommandManager.FocusedElement 冒泡路由，自动扫码时
        // 焦点可能为空导致命令被静默丢弃。若窗口仍未关闭，直接设置 DialogResult
        // 并关闭，效果与 AuthorizeWindow 的命令处理器一致。
        DispatcherTimer.RunOnce(() =>
        {
            if (!IsLoaded)
            {
                return;
            }
            try
            {
                if (TopLevel.GetTopLevel(this) is not Window window)
                {
                    return;
                }
                var dialogResult = window.GetType().GetProperty("DialogResult");
                if (dialogResult is { CanWrite: true })
                {
                    dialogResult.SetValue(window, true);
                }
                window.Close();
            }
            catch
            {
            }
        }, TimeSpan.FromMilliseconds(250));
    }

    private async void RefreshCameraList()
    {
        if (_refreshingCameras)
        {
            return;
        }
        _refreshingCameras = true;
        CameraComboBox.Items.Clear();
        CameraComboBox.Items.Add(new ComboBoxItem { Content = "自动探测（推荐）", Tag = -1 });
        CameraHintText.Text = "正在检测摄像头…";

        try
        {
            var devices = await Task.Run(() => QrCameraDiscovery.Enumerate());
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var device in devices)
                {
                    CameraComboBox.Items.Add(new ComboBoxItem { Content = device.DisplayName, Tag = device.Index });
                }

                _syncingCameraControls = true;
                CameraIndexBox.Text = Settings.CameraIndex.ToString();
                SelectCameraItem(Settings.CameraIndex);
                _syncingCameraControls = false;

                CameraHintText.Text = devices.Count == 0
                    ? "未检测到可用摄像头，可手动指定序号或改用其他认证方式。"
                    : $"检测到 {devices.Count} 个摄像头；验证时优先使用所选摄像头，失败后自动尝试其他摄像头。";
            });
        }
        finally
        {
            _refreshingCameras = false;
        }
    }

    private void SelectCameraItem(int index)
    {
        foreach (var item in CameraComboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is int tag && tag == index)
            {
                CameraComboBox.SelectedItem = item;
                return;
            }
        }
        CameraComboBox.SelectedIndex = -1;
    }

    private bool TryGetCameraIndex(out int index)
    {
        if (int.TryParse(CameraIndexBox.Text, out index) &&
            index >= -1 && index <= QrCameraDiscovery.MaxProbe - 1)
        {
            return true;
        }
        index = Settings.CameraIndex;
        return index >= -1 && index <= QrCameraDiscovery.MaxProbe - 1;
    }

    private void CameraComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingCameraControls || CameraComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not int index)
        {
            return;
        }
        _syncingCameraControls = true;
        CameraIndexBox.Text = index.ToString();
        Settings.CameraIndex = index;
        _syncingCameraControls = false;
    }

    private void CameraIndexBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_syncingCameraControls || !int.TryParse(CameraIndexBox.Text, out var index) ||
            index < -1 || index > QrCameraDiscovery.MaxProbe - 1)
        {
            return;
        }
        Settings.CameraIndex = index;
        _syncingCameraControls = true;
        SelectCameraItem(index);
        _syncingCameraControls = false;
    }

    private void RefreshCamerasButton_OnClick(object sender, RoutedEventArgs e)
    {
        StopEditPreview();
        RefreshCameraList();
    }

    private void TestCameraButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_scanner?.IsRunning == true)
        {
            StopEditPreview();
            return;
        }

        if (!TryGetCameraIndex(out var index))
        {
            CameraHintText.Text = "请输入 -1 到 7 之间的摄像头序号。";
            return;
        }

        StopScanner();
        _scanner = new QrCameraScanner();
        _scanner.FrameUpdated += png => Dispatcher.UIThread.Post(() => SetEditPreview(png));
        _scanner.Error += message => Dispatcher.UIThread.Post(() =>
        {
            CameraHintText.Text = message;
            TestCameraButton.Content = "测试预览";
        });
        _scanner.Start(index, previewOnly: true);
        TestCameraButton.Content = "停止预览";
        CameraHintText.Text = "正在预览所选摄像头；确认画面正常后点击「停止预览」。";
    }

    private void StopEditPreview()
    {
        _scanner?.Dispose();
        _scanner = null;
        SetEditPreview(null);
        TestCameraButton.Content = "测试预览";
    }

    private void SetEditPreview(byte[]? png)
    {
        _editPreviewBitmap?.Dispose();
        _editPreviewBitmap = png is null ? null : new Bitmap(new MemoryStream(png));
        EditPreviewImage.Source = _editPreviewBitmap;
    }

    private void UpdateStatus()
    {
        if (Settings.HasCredential)
        {
            var label = string.IsNullOrWhiteSpace(Settings.Label) ? "已保存凭证" : Settings.Label;
            StatusText.Text = IsEditingMode ? label + "。可重新生成或录入。" : "请扫描凭证二维码完成验证。";
        }
        else
        {
            StatusText.Text = IsEditingMode ? "尚未设置凭证。" : "尚未设置凭证，请改用其他认证方式。";
        }
    }

    private void SetPreview(byte[]? png)
    {
        _previewBitmap?.Dispose();
        _previewBitmap = png is null ? null : new Bitmap(new MemoryStream(png));
        CameraImage.Source = _previewBitmap;
    }

    private void SetQrImage(byte[]? png)
    {
        _qrBitmap?.Dispose();
        _qrBitmap = png is null ? null : new Bitmap(new MemoryStream(png));
        QrImage.Source = _qrBitmap;
    }
}
