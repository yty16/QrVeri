using CommunityToolkit.Mvvm.ComponentModel;

namespace QrVeri.Models;

public partial class QrVeriSettings : ObservableObject
{
    [ObservableProperty] private string _secretHash = string.Empty;
    [ObservableProperty] private string _salt = string.Empty;
    [ObservableProperty] private string _label = string.Empty;
    [ObservableProperty] private int _cameraIndex = 0;

    public bool HasCredential => !string.IsNullOrWhiteSpace(SecretHash) && !string.IsNullOrWhiteSpace(Salt);
}
