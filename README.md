# CursorKit (Godot C# addon)

Cursor / input-mode ownership stack for Godot 4 / C#: a push/pop autoload
that owns `Input.MouseMode` so multiple overlapping UI layers (ESC menu over
a card panel over the game) never fight each other for the cursor.
Dependency-free — only `using Godot` / `System`.

## Files

| File | Role |
|------|------|
| `InputModeManager.cs` | `InputModeManager : Node` — the autoload, plus the `InputMode` enum. |
| `Log.cs` | Minimal `GD.Print`/`PushWarning` shim, tagged `[CursorKit]`. |

## Install

```bash
git submodule add -b stitchability git@repo.billbert.co:yalt/CursorKit.git addons/CursorKit
```

## Wiring

Register the autoload in `project.godot`:

```ini
[autoload]
InputModeManager="*res://addons/CursorKit/InputModeManager.cs"
```

Then use it. To capture the mouse for a player or camera, push `InputMode.Captured` while it is active and pop it when it leaves. Never assign `Input.MouseMode` yourself.

```csharp
using Godot;
using CursorKit;

public partial class Player : CharacterBody3D
{
    public override void _Ready()
    {
        InputModeManager.Instance.Push(InputMode.Captured);   // autoload prints "[CursorKit] live"
    }

    public override void _ExitTree()
    {
        InputModeManager.Instance.Pop();
    }
}
```

Running the game prints `[CursorKit] live` once.

The autoload boots with `InputMode.Visible` pushed automatically. Register it
script-first (a single `Node`, no scene).

## API

```csharp
using CursorKit;

// Any overlay that wants to change the cursor mode while it is open:
public override void _Ready()
{
    InputModeManager.Instance.Push(InputMode.Captured);
    InputModeManager.Instance.RegisterOverlay();
}

public override void _ExitTree()
{
    InputModeManager.Instance.Pop();
    InputModeManager.Instance.UnregisterOverlay();
}
```

- `InputMode.Captured` / `.Visible` / `.Confined` map onto
  `Input.MouseModeEnum.Captured` / `.Visible` / `.Confined`.
- `CurrentMode` is the stack top, or `InputMode.Visible` on an empty stack.
- `Push(InputMode)` / `Pop()` are the whole ownership contract — see
  **Porting caveats** below.
- `RegisterOverlay()` / `UnregisterOverlay()` maintain a DEBUG-build-only
  drift counter (see caveats); they do not affect `CurrentMode` or
  `Input.MouseMode` on their own.
- `[Signal] ModeChangedEventHandler(int newMode)` fires on every stack
  mutation, including the boot push.

## Porting caveats

This module is a coupling-cut of TerryLingers'
`scripts/managers/InputModeManager.cs`, not a straight copy.

- **A push/pop stack — the top entry wins, and every overlay must `Push` on
  `_Ready` and `Pop` on exit or the stack desyncs and the cursor gets
  stuck.** That discipline is the module's whole contract; the class doc
  names it.
- **Sets `Input.MouseMode` directly**, so a host that also sets it will
  fight this module. `ApplyTopMode()` is the only place in the module that
  touches `Input.MouseMode` — consumers should Push/Pop rather than
  assigning to it themselves.
- **`ModeChanged` passes an `int`, not the `InputMode` enum**, because
  Godot signals cannot carry a C# enum value directly. Cast back with
  `(InputMode)newMode` on the receiving end.
- **`Pop()` on an empty stack is guarded.** It logs at **warning** level
  through this module's own `Log` shim and returns, rather than throwing or
  underflowing — verified against the source, which documents this as
  deliberate: exceptions during Godot's signal/teardown pump are worse than a
  logged, silent no-op. Warning rather than error is deliberate too: overlays
  pop during `_ExitTree`, so an extra `Pop()` is a tolerated event, and a host
  with error-log monitoring should not see a hard ERROR for it. `CurrentMode`
  falls back to `InputMode.Visible` when the stack is empty.
- **`RegisterOverlay()` / `UnregisterOverlay()` maintain a private
  overlay-pair counter** compared against stack depth by a
  `[Conditional("DEBUG")]` invariant check. In DEBUG builds, drift between
  an overlay's `Push` and its `Pop` logs `GD.PushWarning` at the next stack
  mutation; release builds skip the check entirely. The counter has no
  public getter and the pair does not itself change `CurrentMode` or
  `Input.MouseMode` — it exists purely to catch unmatched Push/Pop pairs
  during development.

One coupling was cut to make this a standalone, dependency-free module:

1. **`DebugLogger.Instance` → `Log`.** The two `DebugLogger.Instance
   .RegisterModule` / `.Info` calls in `_Ready` are replaced by this
   module's own `Log` shim. `RegisterModule` is dropped entirely —
   per-module debug registration is `DebugLogKit`'s concern, and depending
   on it would violate CursorKit's zero-dependency rule.

**Catalog note:** the source catalog row for this module lists the only
coupling as `DebugLogger.Instance ×2`. That undercounts it: both call sites
also pass `DebugModules.InputMode` as an argument — a *type reference* to
`DebugModules`, a global-namespace host enum defined in
`scripts/data/DebugModules.cs`, plus the `using DebugLoggerKit;` import
needed for `DebugLogger` itself. Neither shows up in a grep for
`.Instance`/`res://`/`DebugLogger` alone if you don't also grep for the
type name. Both are removed here along with the `.Instance` calls — the
module's own `Log.Info(string module, string message)` shim takes a plain
string instead of the enum, so no replacement type reference remains.
