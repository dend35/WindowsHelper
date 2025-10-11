using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows;

namespace RegistryNetworkHelper;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const string ProfilesRegPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Profiles";
    public ObservableCollection<NetworkProfile> Profiles { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        RefreshProfiles();
        UpdateAdminStatus();
    }

    private void UpdateAdminStatus()
    {
        bool isAdmin = IsAdministrator();
        RunAsAdminHintBtn.Content = isAdmin ? "Запущен как администратор" : "Не администратор — запусти от имени администратора";
        RunAsAdminHintBtn.IsEnabled = !isAdmin;
        StatusText.Text = isAdmin ? "" : "Изменение возможно только с правами администратора.";
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshProfiles();
    }

    private void RunAsAdminHintBtn_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(IsAdministrator()
                ? "У тебя есть права администратора."
                : "Приложение запущено без прав администратора. Чтобы менять категории, перезапусти приложение как администратор.",
            "Права администратора", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RefreshProfiles()
    {
        Profiles.Clear();

        // Попытаемся читать в 64-битной и 32-битной view
        ReadProfilesFromView(RegistryView.Registry64);
        ReadProfilesFromView(RegistryView.Registry32);

        // Удалим дубликаты по Id (если оба вида вернули одно и то же)
        var unique = new System.Collections.Generic.Dictionary<string, NetworkProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Profiles)
        {
            if (!unique.ContainsKey(p.Id)) unique[p.Id] = p;
        }
        Profiles                 = new ObservableCollection<NetworkProfile>(unique.Values);
        ProfilesGrid.ItemsSource = Profiles;
        UpdateAdminStatus();
    }

    private void ReadProfilesFromView(RegistryView view)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var profilesKey = baseKey.OpenSubKey(ProfilesRegPath);
            if (profilesKey == null) return;

            foreach (var sub in profilesKey.GetSubKeyNames())
            {
                try
                {
                    using var pkey = profilesKey.OpenSubKey(sub);
                    if (pkey == null) continue;

                    var profileName = pkey.GetValue("ProfileName") as string ?? "";
                    var description = pkey.GetValue("Description") as string ?? "";
                    object? catObj = pkey.GetValue("Category");
                    int cat = -1;
                    if (catObj is int i) cat                                  = i;
                    else if (catObj is long l) cat                            = (int)l;
                    else if (catObj is byte[] bytes && bytes.Length >= 4) cat = BitConverter.ToInt32(bytes, 0);

                    var category = NetworkCategory.Public;
                    if (Enum.IsDefined(typeof(NetworkCategory), cat)) category = (NetworkCategory)cat;

                    var prof = new NetworkProfile
                    {
                        Id          = sub,
                        ProfileName = profileName,
                        Description = description,
                        Category    = category
                    };

                    Profiles.Add(prof);
                }
                catch { /*skip problem profile*/ }
            }
        }
        catch (Exception ex)
        {
            // Не падаем — показываем сообщение в статусе
            StatusText.Text = "Ошибка чтения реестра: " + ex.Message;
        }
    }

    private void SetCategoryForSelected(NetworkCategory newCategory)
    {
        if (ProfilesGrid.SelectedItem is not NetworkProfile selected)
        {
            MessageBox.Show("Выберите профиль в таблице.", "Нет выбранного профиля", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!IsAdministrator())
        {
            MessageBox.Show("Для изменения профиля запустите программу от имени администратора.", "Нет прав", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            // Пытаемся записать в 64-битный view, если нет — в 32-бит
            bool wrote = TryWriteCategory(RegistryView.Registry64, selected.Id, (int)newCategory);
            if (!wrote) wrote = TryWriteCategory(RegistryView.Registry32, selected.Id, (int)newCategory);

            if (wrote)
            {
                selected.Category = newCategory;
                MessageBox.Show($"Категория профиля '{selected.ProfileName}' изменена на {newCategory}.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show("Не удалось записать в реестр. Возможно, профиль не найден или нет прав.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Ошибка при записи: " + ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool TryWriteCategory(RegistryView view, string profileId, int categoryValue)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var profilesKey = baseKey.OpenSubKey(ProfilesRegPath, writable: true);
            if (profilesKey == null) return false;
            using var pkey = profilesKey.OpenSubKey(profileId, writable: true);
            if (pkey == null) return false;

            pkey.SetValue("Category", categoryValue, RegistryValueKind.DWord);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SetPrivate_Click(object sender, RoutedEventArgs e) => SetCategoryForSelected(NetworkCategory.Private);
    private void SetPublic_Click(object sender, RoutedEventArgs e) => SetCategoryForSelected(NetworkCategory.Public);
    private void SetDomain_Click(object sender, RoutedEventArgs e) => SetCategoryForSelected(NetworkCategory.DomainAuthenticated);
    
    
    private bool TryDeleteProfile(RegistryView view, string profileId)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var profilesKey = baseKey.OpenSubKey(ProfilesRegPath, writable: true);
            if (profilesKey == null) return false;

            profilesKey.DeleteSubKeyTree(profileId, throwOnMissingSubKey: false);
            return true;
        }
        catch
        {
            return false;
        }
    }
    
    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not NetworkProfile selected)
        {
            MessageBox.Show("Выберите профиль для экспорта.", "Нет выбранного профиля",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            ExportProfile(selected); // <-- передаём выбранный профиль
        }
        catch (Exception ex)
        {
            MessageBox.Show("Ошибка при экспорте: " + ex.Message,
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    
    private void OpenInRegedit_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not NetworkProfile selected)
        {
            MessageBox.Show("Выберите профиль для открытия.", "Нет выбранного профиля",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            string regPath = $@"HKEY_LOCAL_MACHINE\{ProfilesRegPath}\{selected.Id}";
            string cmd = $"/select,\"{regPath}\"";

            var psi = new ProcessStartInfo
            {
                FileName        = "regedit.exe",
                Arguments       = cmd,
                UseShellExecute = true,
                Verb            = "runas" // запустить regedit от администратора
            };

            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Ошибка при запуске regedit: " + ex.Message,
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    
    
    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
{
    if (ProfilesGrid.SelectedItem is not NetworkProfile selected)
    {
        MessageBox.Show("Выберите профиль, который хотите удалить.", "Нет выбранного профиля",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return;
    }

    if (!IsAdministrator())
    {
        MessageBox.Show("Для удаления профиля запустите программу от имени администратора.",
            "Нет прав", MessageBoxButton.OK, MessageBoxImage.Warning);
        return;
    }

    var confirm = MessageBox.Show(
        $"Удалить профиль сети «{selected.ProfileName}»?\n\n" +
        "Перед удалением будет автоматически создана резервная копия (.reg).",
        "Подтверждение удаления",
        MessageBoxButton.YesNo,
        MessageBoxImage.Question);

    if (confirm != MessageBoxResult.Yes)
        return;

    try
    {
        // сначала экспорт
        ExportProfile(selected);

        // потом удалить
        bool deleted = TryDeleteProfile(RegistryView.Registry64, selected.Id)
                    || TryDeleteProfile(RegistryView.Registry32, selected.Id);

        if (deleted)
        {
            Profiles.Remove(selected);
            MessageBox.Show($"Профиль «{selected.ProfileName}» удалён (резервная копия сохранена).",
                "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            MessageBox.Show("Не удалось удалить профиль. Возможно, он не найден или нет прав.",
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    catch (Exception ex)
    {
        MessageBox.Show("Ошибка при удалении: " + ex.Message,
            "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}

// отдельный метод для экспорта, чтобы вызывать и вручную, и из Delete
    private void ExportProfile(NetworkProfile selected)
    {
        try
        {
            // 🗂 Папка резервных копий на рабочем столе
            string backupRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                "NetworkProfilesBackup");
            Directory.CreateDirectory(backupRoot);

            // 🧩 Имя папки для конкретного профиля
            string safeName = MakeSafeFileName(selected.ProfileName);
            string profileDir = Path.Combine(backupRoot, $"{safeName}_{selected.Id}");
            Directory.CreateDirectory(profileDir);

            // 🔹 1. Экспорт основного профиля сети (NetworkList)
            string regPathProfile = $@"HKEY_LOCAL_MACHINE\{ProfilesRegPath}\{selected.Id}";
            string exportPathProfile = Path.Combine(profileDir, "NetworkProfile.reg");
            RunRegExport(regPathProfile, exportPathProfile);

            // 🔹 2. Попытка найти связанный интерфейс TCP/IP
            ExportTcpipInterface(selected, profileDir);

            // 🔹 3. Попытка экспортировать Wi-Fi профиль
            ExportWifiProfile(selected, profileDir);

            MessageBox.Show(
                $"Резервная копия профиля «{selected.ProfileName}» сохранена в:\n{profileDir}",
                "Экспорт завершён",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Ошибка при экспорте: " + ex.Message,
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // 🔧 Универсальный экспорт через reg.exe
private void RunRegExport(string regPath, string exportFile)
{
    var psi = new ProcessStartInfo
    {
        FileName = "reg.exe",
        Arguments = $"export \"{regPath}\" \"{exportFile}\" /y",
        CreateNoWindow = true,
        UseShellExecute = false,
        RedirectStandardError = true
    };

    using var proc = Process.Start(psi);
    proc?.WaitForExit();
}

// 🔍 Поиск интерфейса TCP/IP по GUID профиля
private void ExportTcpipInterface(NetworkProfile selected, string profileDir)
{
    try
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var sigKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Signatures");
        if (sigKey == null) return;

        // Перебор веток Managed/Unmanaged — ищем по совпадению ProfileGuid
        foreach (var type in new[] { "Managed", "Unmanaged" })
        {
            using var sub = sigKey.OpenSubKey(type);
            if (sub == null) continue;

            foreach (var name in sub.GetSubKeyNames())
            {
                using var k = sub.OpenSubKey(name);
                var guid = k?.GetValue("ProfileGuid")?.ToString();
                var interfaceGuid = k?.GetValue("DefaultGatewayMac") ?? k?.GetValue("DnsSuffix");
                if (guid?.Equals(selected.Id, StringComparison.OrdinalIgnoreCase) == true)
                {
                    // нашли подпись, теперь ищем в TCP/IP интерфейсах
                    string interfacesPath = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
                    using var ifBase = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces");
                    if (ifBase == null) return;

                    foreach (var ifName in ifBase.GetSubKeyNames())
                    {
                        using var iface = ifBase.OpenSubKey(ifName);
                        if (iface == null) continue;
                        var dhcpDomain = iface.GetValue("DhcpDomain")?.ToString();
                        var regPathInterface = $@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{ifName}";
                        string exportPathInterface = Path.Combine(profileDir, "TcpipInterface.reg");
                        RunRegExport(regPathInterface, exportPathInterface);
                        return;
                    }
                }
            }
        }
    }
    catch
    {
        // интерфейс может не быть связан явно — пропускаем
    }
}

// 📶 Экспорт Wi-Fi профиля (если существует)
private void ExportWifiProfile(NetworkProfile selected, string profileDir)
{
    try
    {
        string wifiExport = Path.Combine(profileDir, "WifiProfile.xml");

        // команда netsh wlan export profile
        var psi = new ProcessStartInfo
        {
            FileName = "netsh",
            Arguments = $"wlan export profile name=\"{selected.ProfileName}\" folder=\"{profileDir}\" key=clear",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        using var proc = Process.Start(psi);
        proc?.WaitForExit();

        // если netsh сохранил xml под другим именем — переименуем
        var xmls = Directory.GetFiles(profileDir, "*.xml");
        if (xmls.Length > 0 && !File.Exists(wifiExport))
            File.Move(xmls[0], wifiExport, true);
    }
    catch
    {
        // не критично, если Wi-Fi нет
    }
}

// 🧹 Безопасное имя файла
private string MakeSafeFileName(string name)
{
    var invalids = Path.GetInvalidFileNameChars();
    var builder = new StringBuilder(name.Length);
    foreach (char c in name)
        builder.Append(invalids.Contains(c) ? '_' : c);
    return builder.ToString();
}
}

