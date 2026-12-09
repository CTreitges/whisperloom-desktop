using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace WhisperLoom.App.Design;

/// <summary>
/// Ansicht zu <see cref="StagePickerViewModel"/>. Hält selbst den Tastaturfokus und übersetzt Tasten: ↑/↓ und Tab/Umschalt+Tab
/// bewegen die Markierung (Tab verlässt den Wähler nicht – HIG: Listen mit eigener Tastenbedienung), 1–9 wählt sofort, Enter
/// wählt die markierte Stufe, Esc bricht ab. Rechtsklick bzw. Kontextmenü-Taste (Umschalt+F10) auf „Eigene“ öffnet die Liste
/// der eigenen Modi; solange sie offen ist, gehen Tasten an das Filterfeld (nur Esc schließt sie).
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
            // Liste offen: Ziffern und Pfeile gehören dem Filterfeld; Esc schließt nur die Liste.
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

    /// <summary>Taste auf den Wähler anwenden; false = nicht seine Taste.</summary>
    public static bool Handle(StagePickerViewModel vm, Key key, KeyModifiers modifiers)
    {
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

    /// <summary>Kontextmenü-Taste bzw. Umschalt+F10: Tastatur-Weg zur Liste hinter „Eigene“.</summary>
    public static bool IsContextKey(Key key, KeyModifiers modifiers) =>
        key == Key.Apps || (key == Key.F10 && modifiers == KeyModifiers.Shift);
}
