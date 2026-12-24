using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace WhisperLoom.App.Design;

/// <summary>
/// Ansicht zu <see cref="StagePickerViewModel"/>. Hält selbst den Tastaturfokus und übersetzt Tasten: ↑/↓ und Tab/Umschalt+Tab
/// bewegen die Markierung (Tab verlässt den Wähler nicht – HIG: Listen mit eigener Tastenbedienung), 1–9 wählt sofort, Enter
/// wählt die markierte Stufe, Esc bricht ab. Rechtsklick bzw. Kontextmenü-Taste (Umschalt+F10) auf „Eigene“ öffnet die Liste
/// der eigenen Modi; solange sie offen ist, bewegen ↑/↓ die Markierung in ihr, Enter wählt deren Zeile, Esc schließt nur sie,
/// alles andere geht an das Filterfeld.
/// </summary>
// Doku: docs.avaloniaui.net/docs/concepts/input/keyboard (KeyDown, Handled; abgerufen 2026-11-01).
public partial class StagePicker : UserControl
{
    /// <summary>Tasten der Hinweiszeile unter dem Wähler (Vorlage <c>Selection_PickerKeys</c>): ↑↓, 1–9, Enter, Esc.</summary>
    public static readonly IReadOnlyList<string> KeyNames = ["↑ ↓", "1–9", "Enter", "Esc"];

    public StagePicker()
    {
        InitializeComponent();
        // Button wertet nur die linke Taste aus: Rechtsklick kommt als PointerReleased hier an (auch wenn schon behandelt).
        List.AddHandler(PointerReleasedEvent, OnRowReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        // Vor dem Textfeld: Es nähme ↑/↓ sonst für die Schreibmarke.
        OwnFilterBox.AddHandler(KeyDownEvent, OnFilterKey, RoutingStrategies.Tunnel);
    }

    private StagePickerViewModel? _watched;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnPickerChanged;
        }
        _watched = DataContext as StagePickerViewModel;
        if (_watched is not null)
        {
            _watched.PropertyChanged += OnPickerChanged;
        }
    }

    /// <summary>Enter wählt nur, was man sieht: die markierte Zeile der langen Liste ins Bild rollen.</summary>
    private void OnPickerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StagePickerViewModel.OwnHighlighted) or nameof(StagePickerViewModel.IsOwnListOpen)
            && sender is StagePickerViewModel { IsOwnListOpen: true } vm)
        {
            Dispatcher.UIThread.Post(() => OwnItems.ContainerFromIndex(vm.OwnHighlighted)?.BringIntoView(), DispatcherPriority.Loaded);
        }
    }

    private void OnFilterKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.Enter && e.KeyModifiers == KeyModifiers.None && DataContext is StagePickerViewModel { IsOwnListOpen: true } vm)
        {
            e.Handled = Handle(vm, e.Key, e.KeyModifiers);
        }
    }

    private void OnRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Right && e.Source is Control { DataContext: StageOption { IsOwn: true } }
            && DataContext is StagePickerViewModel vm)
        {
            OpenOwnList(vm);
            e.Handled = true;
        }
    }

    /// <summary>Liste öffnen und das Filterfeld fokussieren (Tippen filtert sofort).</summary>
    private void OpenOwnList(StagePickerViewModel vm)
    {
        vm.OpenOwnList();
        if (vm.IsOwnListOpen)
        {
            Dispatcher.UIThread.Post(() => OwnFilterBox.Focus(), DispatcherPriority.Loaded);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (DataContext is StagePickerViewModel { IsOwnListOpen: true } open)
        {
            // Liste offen: Ziffern gehören dem Filterfeld, ↑/↓ und Enter nimmt OnFilterKey; Esc schließt nur die Liste.
            if (e.Key == Key.Escape)
            {
                open.Cancel();
                Focus();
                e.Handled = true;
            }
            return;
        }
        if (DataContext is StagePickerViewModel own && IsContextKey(e.Key, e.KeyModifiers) && own.HighlightedOption is { IsOwn: true })
        {
            OpenOwnList(own);
            e.Handled = true;
            return;
        }
        if (DataContext is StagePickerViewModel vm && Handle(vm, e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>
    /// Taste auf den Wähler anwenden; false = nicht seine Taste. Mit offener Liste „Eigene“ gelten die Tasten ihr, nie den Zeilen
    /// darüber. Der Markierungs-Wähler unter Windows hat keinen Fokus, seine Tasten kommen alle hier an.
    /// </summary>
    public static bool Handle(StagePickerViewModel vm, Key key, KeyModifiers modifiers)
    {
        if (vm.IsOwnListOpen)
        {
            return HandleOwn(vm, key, modifiers);
        }
        if (IsContextKey(key, modifiers) && vm.HighlightedOption is { IsOwn: true })
        {
            vm.OpenOwnList();
            return true;
        }
        switch (key)
        {
            case Key.Down:
                vm.Move(1);
                return true;
            case Key.Up:
                vm.Move(-1);
                return true;
            case Key.Tab:
                vm.Move(modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                return true;
            case Key.Enter:
                vm.Confirm();
                return true;
            case Key.Escape:
                vm.Cancel();
                return true;
            case >= Key.D0 and <= Key.D9 when modifiers == KeyModifiers.None:
                return vm.ChooseNumber(key - Key.D0);
            case >= Key.NumPad0 and <= Key.NumPad9 when modifiers == KeyModifiers.None:
                return vm.ChooseNumber(key - Key.NumPad0);
            default:
                return false;
        }
    }

    private static bool HandleOwn(StagePickerViewModel vm, Key key, KeyModifiers modifiers)
    {
        switch (key)
        {
            case Key.Down:
                vm.MoveOwn(1);
                return true;
            case Key.Up:
                vm.MoveOwn(-1);
                return true;
            case Key.Tab:
                vm.MoveOwn(modifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                return true;
            case Key.Enter:
                vm.PickOwn(vm.HighlightedOwn);
                return true;
            case Key.Escape:
                vm.Cancel();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Kontextmenü-Taste bzw. Umschalt+F10: Tastatur-Weg zur Liste hinter „Eigene“.</summary>
    public static bool IsContextKey(Key key, KeyModifiers modifiers) =>
        key == Key.Apps || (key == Key.F10 && modifiers == KeyModifiers.Shift);
}
