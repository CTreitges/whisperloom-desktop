using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;

namespace WhisperLoom.App.Views.Settings;

/// <summary>Seite „System“; Export und Import öffnen die Dateiauswahl des Systems.</summary>
public partial class SystemPage : UserControl
{
    // Doku: docs.avaloniaui.net/docs/concepts/services/storage-provider (abgerufen 2026-10-31).
    private static readonly FilePickerFileType JsonFiles = new("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"] };

    /// <summary>Enter wurde auf „Änderungen übernehmen“ gedrückt und seitdem nicht losgelassen.</summary>
    private bool _enterHeld;

    private TopLevel? _window;

    public SystemPage()
    {
        InitializeComponent();
        ApplyImportButton.AddHandler(KeyDownEvent, OnApplyKeyDown, RoutingStrategies.Tunnel);
        SyncChanged.PropertyChanged += (_, e) =>
        {
            // Von leer zu Hinweis; beim Aufbau der Seite (vorher null) rollt nichts.
            if (e.Property == HintRow.TextProperty && e is { OldValue: "", NewValue: string { Length: > 0 } })
            {
                // Nach dem Layout; zuerst die Warnungen, dann der Hinweis darüber, damit beides im Bild ist, wenn es passt.
                Dispatcher.UIThread.Post(() =>
                {
                    // Der Knopf war beim Rechnen kurz gesperrt und hat dabei den Fokus verloren; er wird gleich wieder gebraucht.
                    if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
                    {
                        ApplyImportButton.Focus();
                    }
                    SyncStatus.BringIntoView();
                    SyncChanged.BringIntoView();
                }, DispatcherPriority.Background);
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Am Fenster: Während die neue Vorschau berechnet wird, ist der Knopf gesperrt und hat den Fokus nicht.
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.RemoveHandler(KeyUpEvent, OnWindowKeyUp);
        _window = null;
        _enterHeld = false;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>
    /// Je Druck zählt Enter einmal: Avalonias Knopf löst bei jeder Tastenwiederholung aus (<c>Button.OnKeyDown</c>, 12.1.4), eine
    /// gehaltene Taste übernähme sonst eine neue Vorschau, die niemand gelesen hat. Die Leertaste löst erst beim Loslassen aus.
    /// </summary>
    private void OnApplyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }
        if (_enterHeld)
        {
            e.Handled = true;
        }
        _enterHeld = true;
    }

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _enterHeld = false;
        }
    }

    private SyncViewModel? Sync => (DataContext as SystemPageViewModel)?.Sync;

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (Sync is not { } sync || Storage is not { } storage)
        {
            return;
        }
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.Instance["Sync_Export"],
            SuggestedFileName = SyncViewModel.SuggestedFileName,
            DefaultExtension = "json",
            FileTypeChoices = [JsonFiles],
        });
        if (file is null)
        {
            return;
        }
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(sync.ExportJson());
            sync.ExportDone(file.Name);
        }
        catch (IOException)
        {
            sync.Status = Loc.Instance["Sync_ExportFailed"];
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (Sync is not { } sync || Storage is not { } storage)
        {
            return;
        }
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Instance["Sync_Import"],
            AllowMultiple = false,
            FileTypeFilter = [JsonFiles],
        });
        if (files.Count == 0)
        {
            return;
        }
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            await sync.Preview(await reader.ReadToEndAsync());
        }
        catch (IOException)
        {
            sync.Status = Loc.Instance["Sync_Invalid"];
        }
    }
}
