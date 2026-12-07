using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

namespace PCOptimizer;

internal sealed class StartupBackup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public string Location { get; set; } = "";
    public string EntryType { get; set; } = "";
    public string Hive { get; set; } = "";
    public string RegistryView { get; set; } = "";
    public string SubKeyPath { get; set; } = "";
    public string ValueName { get; set; } = "";
    public string RegistryKind { get; set; } = "";
    public string ValueData { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string DisabledPath { get; set; } = "";
}

public sealed class StartupEntry : INotifyPropertyChanged
{
    private bool _isEnabled;

    internal StartupEntry(StartupBackup data, bool isEnabled)
    {
        Data = data;
        _isEnabled = isEnabled;
    }

    internal StartupBackup Data { get; }

    public string Name => Data.Name;
    public string Command => Data.Command;
    public string Location => Data.Location;
    public string TypeLabel => Data.EntryType == "Registry" ? "Registre Windows" : "Dossier de démarrage";

    public bool IsEnabled => _isEnabled;
    public string ActionLabel => _isEnabled ? "DÉSACTIVER" : "RÉACTIVER";
    public string StatusLabel => _isEnabled ? "ACTIF" : "DÉSACTIVÉ";
    public Brush StatusColor => _isEnabled
        ? new SolidColorBrush(Color.FromRgb(82, 230, 174))
        : new SolidColorBrush(Color.FromRgb(255, 180, 95));

    internal void SetEnabled(bool value)
    {
        if (_isEnabled == value)
            return;

        _isEnabled = value;
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(ActionLabel));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusColor));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public partial class StartupManagerWindow : Window
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly string AppDataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCOptimizer");
    private static readonly string BackupFile = Path.Combine(AppDataDir, "startup-disabled.json");
    private static readonly string DisabledFolder = Path.Combine(AppDataDir, "DisabledStartup");

    private readonly ObservableCollection<StartupEntry> _entries = new();
    private ICollectionView? _entriesView;

    public StartupManagerWindow()
    {
        InitializeComponent();
        StartupList.ItemsSource = _entries;
        _entriesView = CollectionViewSource.GetDefaultView(_entries);
        _entriesView.Filter = FilterEntry;
        RefreshEntries();
    }

    private bool FilterEntry(object item)
    {
        if (item is not StartupEntry entry)
            return false;

        var query = SearchBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(query))
            return true;

        return entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
               || entry.Command.Contains(query, StringComparison.OrdinalIgnoreCase)
               || entry.Location.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => _entriesView?.Refresh();

    private void Refresh_Click(object sender, RoutedEventArgs e)
        => RefreshEntries();

    private void RefreshEntries()
    {
        try
        {
            var backups = LoadBackups();
            var activeItems = ReadActiveEntries();
            var activeIds = new HashSet<string>(
                activeItems.Select(item => item.Id), StringComparer.OrdinalIgnoreCase);

            _entries.Clear();

            foreach (var item in activeItems.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                _entries.Add(new StartupEntry(item, true));

            foreach (var item in backups
                         .Where(item => !activeIds.Contains(item.Id))
                         .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                _entries.Add(new StartupEntry(item, false));

            _entriesView?.Refresh();
            UpdateCounters();
            StatusText.Text = $"Analyse terminée : {_entries.Count} élément(s) détecté(s).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Lecture impossible : {ex.Message}";
        }
    }

    private void UpdateCounters()
    {
        TotalCountText.Text = _entries.Count.ToString();
        EnabledCountText.Text = _entries.Count(item => item.IsEnabled).ToString();
        DisabledCountText.Text = _entries.Count(item => !item.IsEnabled).ToString();
    }

    private static List<StartupBackup> ReadActiveEntries()
    {
        var items = new List<StartupBackup>();
        AddRegistryEntries(items, RegistryHive.CurrentUser, RegistryView.Registry64);
        AddRegistryEntries(items, RegistryHive.LocalMachine, RegistryView.Registry64);
        AddRegistryEntries(items, RegistryHive.LocalMachine, RegistryView.Registry32);
        AddStartupFolderEntries(items);
        return items;
    }

    private static void AddRegistryEntries(
        ICollection<StartupBackup> items,
        RegistryHive hive,
        RegistryView view)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var key = baseKey.OpenSubKey(RunSubKey, writable: false);
        if (key is null)
            return;

        foreach (var valueName in key.GetValueNames())
        {
            try
            {
                var valueKind = key.GetValueKind(valueName);
                if (valueKind is not (RegistryValueKind.String or RegistryValueKind.ExpandString))
                    continue;

                var value = key.GetValue(
                    valueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                var hiveLabel = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
                var viewLabel = view == RegistryView.Registry32 ? "32 bits" : "64 bits";
                var location = hive == RegistryHive.CurrentUser
                    ? "HKCU · Exécution automatique"
                    : $"HKLM · Exécution automatique ({viewLabel})";

                items.Add(new StartupBackup
                {
                    Id = CreateRegistryId(hive, view, RunSubKey, valueName),
                    Name = valueName,
                    Command = value,
                    Location = location,
                    EntryType = "Registry",
                    Hive = hive.ToString(),
                    RegistryView = view.ToString(),
                    SubKeyPath = RunSubKey,
                    ValueName = valueName,
                    RegistryKind = valueKind.ToString(),
                    ValueData = value
                });
            }
            catch
            {
                // Une valeur illisible ne bloque pas l'analyse des autres entrées.
            }
        }
    }

    private static void AddStartupFolderEntries(ICollection<StartupBackup> items)
    {
        var folders = new[]
        {
            (Path: Environment.GetFolderPath(Environment.SpecialFolder.Startup), Label: "Dossier utilisateur"),
            (Path: Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Label: "Dossier commun")
        };

        foreach (var (folder, label) in folders.DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;

            string[] files;
            try
            {
                files = Directory.GetFiles(folder);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                try
                {
                    var extension = Path.GetExtension(file);
                    if (string.IsNullOrWhiteSpace(extension))
                        continue;

                    var fullPath = Path.GetFullPath(file);
                    items.Add(new StartupBackup
                    {
                        Id = CreateFileId(fullPath),
                        Name = Path.GetFileNameWithoutExtension(fullPath),
                        Command = fullPath,
                        Location = label,
                        EntryType = "StartupFolder",
                        SourcePath = fullPath
                    });
                }
                catch
                {
                    // Les fichiers sans accès ne doivent pas empêcher l'analyse du dossier.
                }
            }
        }
    }

    private static string CreateRegistryId(
        RegistryHive hive, RegistryView view, string subKey, string valueName)
        => $"REG|{hive}|{view}|{subKey}|{valueName}".ToUpperInvariant();

    private static string CreateFileId(string path)
        => $"FILE|{Path.GetFullPath(path)}".ToUpperInvariant();

    private static List<StartupBackup> LoadBackups()
    {
        if (!File.Exists(BackupFile))
            return new List<StartupBackup>();

        try
        {
            return JsonSerializer.Deserialize<List<StartupBackup>>(
                       File.ReadAllText(BackupFile, Encoding.UTF8))
                   ?? new List<StartupBackup>();
        }
        catch (Exception ex)
        {
            throw new InvalidDataException(
                $"La sauvegarde des éléments désactivés est illisible. Aucun changement n'a été effectué. {ex.Message}", ex);
        }
    }

    private static void SaveBackups(IReadOnlyCollection<StartupBackup> backups)
    {
        Directory.CreateDirectory(AppDataDir);
        var temporaryFile = BackupFile + ".tmp";
        var json = JsonSerializer.Serialize(backups, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temporaryFile, json, Encoding.UTF8);
        File.Move(temporaryFile, BackupFile, overwrite: true);
    }

    private void ToggleEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.Tag is not StartupEntry entry)
            return;

        try
        {
            if (entry.IsEnabled)
            {
                DisableEntry(entry);
                StatusText.Text = $"« {entry.Name} » ne démarrera plus automatiquement.";
            }
            else
            {
                EnableEntry(entry);
                StatusText.Text = $"« {entry.Name} » a été réactivé.";
            }

            RefreshEntries();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Opération impossible : {ex.Message}";
        }
    }

    private static void DisableEntry(StartupEntry entry)
    {
        var data = entry.Data;
        var backups = LoadBackups();
        if (backups.Any(item => string.Equals(item.Id, data.Id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Cet élément est déjà présent dans la sauvegarde.");

        if (data.EntryType == "Registry")
        {
            var hive = Enum.Parse<RegistryHive>(data.Hive);
            var view = Enum.Parse<RegistryView>(data.RegistryView);
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(data.SubKeyPath, writable: true)
                            ?? throw new InvalidOperationException("La clé de démarrage est introuvable.");

            if (!key.GetValueNames().Contains(data.ValueName, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Cette entrée a déjà été modifiée par Windows ou un autre logiciel.");

            var kind = key.GetValueKind(data.ValueName);
            if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString))
                throw new InvalidOperationException("Type de valeur non pris en charge : aucune modification effectuée.");

            var value = key.GetValue(
                data.ValueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
            var backup = CopyData(data);
            backup.RegistryKind = kind.ToString();
            backup.ValueData = value;

            backups.Add(backup);
            SaveBackups(backups);

            try
            {
                key.DeleteValue(data.ValueName, throwOnMissingValue: true);
            }
            catch
            {
                backups.RemoveAll(item => string.Equals(item.Id, data.Id, StringComparison.OrdinalIgnoreCase));
                SaveBackups(backups);
                throw;
            }

            return;
        }

        if (data.EntryType == "StartupFolder")
        {
            if (string.IsNullOrWhiteSpace(data.SourcePath) || !File.Exists(data.SourcePath))
                throw new FileNotFoundException("Le raccourci ou fichier de démarrage n'existe plus.", data.SourcePath);

            Directory.CreateDirectory(DisabledFolder);
            var disabledPath = Path.Combine(
                DisabledFolder, $"{Guid.NewGuid():N}{Path.GetExtension(data.SourcePath)}");

            File.Copy(data.SourcePath, disabledPath, overwrite: false);
            var backup = CopyData(data);
            backup.DisabledPath = disabledPath;
            backups.Add(backup);

            try
            {
                SaveBackups(backups);
                File.Delete(data.SourcePath);
            }
            catch
            {
                backups.RemoveAll(item => string.Equals(item.Id, data.Id, StringComparison.OrdinalIgnoreCase));
                try { SaveBackups(backups); } catch { }
                try { File.Delete(disabledPath); } catch { }
                throw;
            }

            return;
        }

        throw new InvalidOperationException("Type d'entrée inconnu.");
    }

    private static void EnableEntry(StartupEntry entry)
    {
        var data = entry.Data;
        var backups = LoadBackups();
        var backup = backups.FirstOrDefault(item =>
            string.Equals(item.Id, data.Id, StringComparison.OrdinalIgnoreCase));

        if (backup is null)
            throw new InvalidOperationException("La sauvegarde de cet élément est introuvable.");

        if (backup.EntryType == "Registry")
        {
            var hive = Enum.Parse<RegistryHive>(backup.Hive);
            var view = Enum.Parse<RegistryView>(backup.RegistryView);
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.CreateSubKey(backup.SubKeyPath, writable: true)
                            ?? throw new InvalidOperationException("Impossible d'ouvrir la clé de démarrage.");

            if (key.GetValueNames().Contains(backup.ValueName, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Une valeur du même nom existe déjà. Elle n'a pas été écrasée.");

            var kind = Enum.Parse<RegistryValueKind>(backup.RegistryKind);
            key.SetValue(backup.ValueName, backup.ValueData, kind);
            backups.RemoveAll(item => string.Equals(item.Id, backup.Id, StringComparison.OrdinalIgnoreCase));
            SaveBackups(backups);
            return;
        }

        if (backup.EntryType == "StartupFolder")
        {
            if (string.IsNullOrWhiteSpace(backup.SourcePath) || string.IsNullOrWhiteSpace(backup.DisabledPath))
                throw new InvalidOperationException("Les informations de restauration sont incomplètes.");
            if (!File.Exists(backup.DisabledPath))
                throw new FileNotFoundException("La copie de sauvegarde du raccourci est introuvable.", backup.DisabledPath);
            if (File.Exists(backup.SourcePath))
                throw new IOException("Un fichier existe déjà à l'emplacement d'origine. Il n'a pas été écrasé.");

            var directory = Path.GetDirectoryName(backup.SourcePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            File.Copy(backup.DisabledPath, backup.SourcePath, overwrite: false);
            File.Delete(backup.DisabledPath);
            backups.RemoveAll(item => string.Equals(item.Id, backup.Id, StringComparison.OrdinalIgnoreCase));
            SaveBackups(backups);
            return;
        }

        throw new InvalidOperationException("Type de sauvegarde inconnu.");
    }

    private static StartupBackup CopyData(StartupBackup source)
        => new()
        {
            Id = source.Id,
            Name = source.Name,
            Command = source.Command,
            Location = source.Location,
            EntryType = source.EntryType,
            Hive = source.Hive,
            RegistryView = source.RegistryView,
            SubKeyPath = source.SubKeyPath,
            ValueName = source.ValueName,
            RegistryKind = source.RegistryKind,
            ValueData = source.ValueData,
            SourcePath = source.SourcePath,
            DisabledPath = source.DisabledPath
        };
}
