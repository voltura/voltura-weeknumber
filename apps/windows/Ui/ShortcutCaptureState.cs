using VolturaWeekNumber.Features.Settings;

namespace VolturaWeekNumber.Ui;

internal sealed class ShortcutCaptureState(ActivationShortcut? initial)
{
    private readonly HashSet<int> _pressedKeys = [];
    private ActivationShortcut? _lastCompleted = initial;

    internal ActivationShortcut? Candidate { get; private set; } = initial;
    internal IReadOnlyList<ShortcutKeyPart> Preview { get; private set; } =
        ShortcutDisplay.Parts(initial);

    internal bool KeyDown(int virtualKey)
    {
        if (!_pressedKeys.Add(virtualKey))
        {
            return false;
        }

        if (ActivationShortcut.IsModifier(virtualKey))
        {
            Candidate = null;
            Preview = ShortcutDisplay.Parts(Windows, Control, Alt, Shift);
        }
        else
        {
            _lastCompleted = new(Windows, Control, Alt, Shift, virtualKey);
            RestoreCompleted();
        }

        return true;
    }

    internal bool KeyUp(int virtualKey)
    {
        // Let Windows see releases for keys pressed before the dialog opened,
        // or passed through to a focused button (in particular Space).
        if (!_pressedKeys.Remove(virtualKey))
        {
            return false;
        }

        if (Candidate is null && ActivationShortcut.IsModifier(virtualKey))
        {
            if (HasNonShiftModifier || Shift)
            {
                Preview = ShortcutDisplay.Parts(Windows, Control, Alt, Shift);
            }
            else
            {
                RestoreCompleted();
            }
        }

        return true;
    }

    internal void Navigate(int virtualKey)
    {
        _pressedKeys.Add(virtualKey);
        RestoreCompleted();
    }

    internal void Clear()
    {
        Reset(null);
    }

    internal void Reset(ActivationShortcut? shortcut)
    {
        _lastCompleted = shortcut;
        ReleaseModifiers();
    }

    internal void ReleaseModifiers()
    {
        _pressedKeys.Clear();
        RestoreCompleted();
    }

    internal bool AltDown => Alt;
    internal bool HasNonShiftModifier => Windows || Control || Alt;
    internal bool ShiftDown => Shift;

    private void RestoreCompleted()
    {
        Candidate = _lastCompleted;
        Preview = ShortcutDisplay.Parts(Candidate);
    }

    private bool Windows => ContainsAny(0x5B, 0x5C);
    private bool Control => ContainsAny(0x11, 0xA2, 0xA3);
    private bool Alt => ContainsAny(0x12, 0xA4, 0xA5);
    private bool Shift => ContainsAny(0x10, 0xA0, 0xA1);

    private bool ContainsAny(params int[] keys) => keys.Any(_pressedKeys.Contains);
}
