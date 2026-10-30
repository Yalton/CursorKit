using Godot;
using System.Collections.Generic;

namespace CursorKit;

/// <summary>
/// Autoload cursor / input-mode ownership stack. Push() / Pop() drive
/// <c>Input.MouseMode</c> via <see cref="ApplyTopMode"/>; the stack top (or
/// <see cref="InputMode.Visible"/> on empty) is the current cursor mode.
///
/// Every UI overlay (menus, card panels, dialogs, etc.) that wants to change
/// the cursor mode MUST push on <c>_Ready</c> and pop on <c>_ExitTree</c> —
/// that pairing is this module's whole contract. Skip it and the stack
/// desyncs: the cursor gets stuck in whatever mode the last unmatched push
/// left behind.
///
/// This is the ONLY place that should assign to <c>Input.MouseMode</c>;
/// consumers Push / Pop instead of touching it directly, or they will fight
/// this module for ownership.
/// </summary>
public partial class InputModeManager : Node
{
    private static bool _liveMarkerPrinted;
    public static InputModeManager Instance { get; private set; } = null!;

    /// <summary>
    /// Emitted on every <see cref="ApplyTopMode"/> — including the boot push.
    /// Signal payload is the <c>int</c> value of <see cref="CurrentMode"/>
    /// because Godot signals cannot carry a C# enum directly.
    /// </summary>
    [Signal] public delegate void ModeChangedEventHandler(int newMode);

    // Internal stack — most-recent-push at the end.
    private readonly List<InputMode> _stack = new();

    // Overlay-pair counter (cursor-strand mitigation). Bumps on
    // RegisterOverlay, decrements on UnregisterOverlay. Compared against
    // stack depth in DEBUG builds only; it has no public getter and affects
    // nothing observable outside a DEBUG-build warning.
    private int _overlayCount;

    /// <summary>
    /// Top of the stack, or <see cref="InputMode.Visible"/> when empty.
    /// </summary>
    public InputMode CurrentMode => _stack.Count > 0 ? _stack[^1] : InputMode.Visible;

    private const string ModuleName = "InputMode";

    public override void _Ready()
    {
        if (!_liveMarkerPrinted)
        {
            _liveMarkerPrinted = true;
            GD.Print("[CursorKit] live");
        }
        Instance = this;
        Log.Info(ModuleName, "initializing");
        // Boot push: the scene comes up with the cursor Visible.
        Push(InputMode.Visible);
        Log.Info(ModuleName, $"initialized (depth={_stack.Count}, mode={CurrentMode})");
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null!;
    }

    /// <summary>
    /// Push a mode onto the stack. The new mode becomes
    /// <see cref="CurrentMode"/> and <see cref="ApplyTopMode"/> drives
    /// <c>Input.MouseMode</c> + emits <see cref="SignalName.ModeChanged"/>.
    /// </summary>
    public void Push(InputMode mode)
    {
        _stack.Add(mode);
        ApplyTopMode();
        CheckInvariant();
    }

    /// <summary>
    /// Pop the top of the stack. Popping an empty stack logs a warning via
    /// <see cref="Log.Warning"/> but does NOT throw — a module whose cleanup
    /// path can throw during teardown (overlays pop during <c>_ExitTree</c>)
    /// is dangerous, and this case is itself tolerated/expected there, so it
    /// is logged at Warning rather than Error. After a no-op Pop,
    /// <see cref="CurrentMode"/> remains <see cref="InputMode.Visible"/> via
    /// the empty-stack fallback.
    /// </summary>
    public void Pop()
    {
        if (_stack.Count == 0)
        {
            Log.Warning(ModuleName, "Pop: stack already empty (unmatched Pop — check overlay lifecycle)");
            return;
        }
        _stack.RemoveAt(_stack.Count - 1);
        ApplyTopMode();
        CheckInvariant();
    }

    /// <summary>
    /// Overlay-pair counter increment. Call from an overlay's <c>_Ready</c>
    /// alongside <see cref="Push"/>. Pairs with <see cref="UnregisterOverlay"/>
    /// in <c>_ExitTree</c>. The counter is consumed only by the DEBUG-build
    /// <see cref="CheckInvariant"/> — release builds skip it entirely.
    /// </summary>
    public void RegisterOverlay()
    {
        _overlayCount++;
        CheckInvariant();
    }

    /// <summary>
    /// Overlay-pair counter decrement. Call from an overlay's
    /// <c>_ExitTree</c> alongside <see cref="Pop"/>. See
    /// <see cref="RegisterOverlay"/>.
    /// </summary>
    public void UnregisterOverlay()
    {
        _overlayCount--;
        CheckInvariant();
    }

    // Applies the current stack top to Input.MouseMode and emits ModeChanged.
    // This is the ONLY place in the module that assigns to Input.MouseMode.
    private void ApplyTopMode()
    {
        Input.MouseMode = CurrentMode switch
        {
            InputMode.Captured => Input.MouseModeEnum.Captured,
            InputMode.Visible => Input.MouseModeEnum.Visible,
            InputMode.Confined => Input.MouseModeEnum.Confined,
            _ => Input.MouseModeEnum.Visible,
        };
        EmitSignal(SignalName.ModeChanged, (int)CurrentMode);
    }

    // Debug-build cursor-strand invariant. Stack depth MUST be at least
    // (_overlayCount + 1) — the +1 accounts for the boot Visible push from
    // _Ready, which is never popped. Drift here means an overlay registered
    // without pushing, or popped without unregistering. Warning rather than
    // assert: the goal is to surface the bug at the next mutation, not to
    // crash a release build mid-session.
    [System.Diagnostics.Conditional("DEBUG")]
    private void CheckInvariant()
    {
        if (_stack.Count < _overlayCount + 1)
        {
            Log.Warning(ModuleName,
                $"stack/overlay drift detected (depth={_stack.Count}, overlays={_overlayCount}). " +
                "Verify every Push pairs with a Pop and every RegisterOverlay pairs with an UnregisterOverlay.");
        }
    }
}

/// <summary>
/// Mouse-cursor mode for the <see cref="InputModeManager"/> stack.
/// </summary>
public enum InputMode
{
    Captured,
    Visible,
    Confined,
}
