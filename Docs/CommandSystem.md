# CloudScope Command System

CloudScope is driven by one command system, built on the useful parts of the AutoCAD command
model without depending on Autodesk assemblies. Everything the viewer can do is a command;
menus, toolbars, shortcuts, scripts and viewport picks are ways of issuing one, not separate
paths into the viewer.

The runtime, the prompt API, the command table, the system variables and the undo manager
live in `CloudScope.Core/Commands`. `ViewerCommandDispatcher` is the canonical command boundary
for every renderer and shell; UI projects are adapters over it and add no commands.

## Writing a command

A command is a public method marked with `CommandMethodAttribute`. It returns
`IEnumerable<PromptStep>` and takes a `CommandContext`:

```csharp
[CommandMethod("ROTATE", "RO", Flags = CommandFlags.NoUndoMarker,
    Group = CommandGroup.Edit, Scope = CommandScope.Document,
    Summary = "Rotates the selection volume about a world axis.",
    Syntax = "ROTATE [X/Y/Z] <angle in degrees>")]
public IEnumerable<PromptStep> Rotate(CommandContext context)
{
    var viewer = context.GetTarget<ViewerController>();
    Editor ed = context.Editor;

    PromptStep axis = ed.GetKeywords("Specify rotation axis [X/Y/Z] <Z>:", AxisKeywords)
                        .WithDefaultKeyword("Z");
    yield return axis;

    PromptDoubleStep angle = ed.GetDouble("Specify rotation angle in degrees:");
    yield return angle;
    if (!angle.IsOk) yield break;

    ed.WriteMessage(viewer.RotateActiveSelection(angle.Single, AxisIndex(axis.Keyword)));
}
```

The body is a coroutine: it yields the question it wants answered and reads the answer on the
next line. A command therefore keeps its state in locals, not in fields on the command class,
and the code reads in the order the user is asked.

**Cancelling costs nothing to write.** `Escape` disposes the iterator, which resumes the body
at its `yield` and runs any `finally` block. A command that leaves something live — `SELECT`
leaves a selection volume on screen — puts it away in `finally`. There is no per-command reset
switch to keep in step with the prompts.

`Summary` is required: registration fails without it, because `HELP` is generated from the
table and a hand-written command list is the thing that rots.

## Asking questions

`Editor` is the command line as a command sees it. Each method returns a step to yield:

| Method | Answers with |
| --- | --- |
| `GetKeywords` | one of the prompt's keywords |
| `GetString`, `GetLine` | free text (`GetLine` takes the rest of the line, spaces included) |
| `GetInteger`, `GetDouble`, `GetDistance` | a number, optionally ranged (`GetDistance` is non-negative) |
| `GetPoint`, `GetCorner` | a world point, typed as `x,y,z` **or picked in the viewport** |
| `GetScreenPoint` | a viewport pixel position, typed as `x,y` or clicked |
| `GetFileNameForOpen`, `GetFileNameForSave`, `GetDirectory` | one path argument (quote spaces in a complete command), or the whole typed/dialog response at a file prompt |

Every step reports a `PromptStatus`: `OK`, `Keyword`, `Cancel` or `None` (Enter with no
default). Steps are configured fluently — `.WithDefault(…)`, `.WithRange(…)`,
`.WithKeywords(…)`, `.WithDefaultKeyword(…)`, `.TakingRest()`.

A pending point prompt owns the next viewport click: `ViewerController.MouseDown` hands it to
the command instead of treating it as a selection gesture. This is why `ZOOM Window`, `MOVE`,
`PIVOT` and `PAN` are interactive without any of them having a second, gesture-shaped
implementation.

## Runtime behaviour

- Command and keyword matching is case-insensitive; a keyword's capitalised letters define its
  abbreviation (`CONFirm` accepts `CONF`).
- Arguments on the command line answer successive prompts, so `ZOOM W 10,10 200,200` runs
  without stopping. A prompt with nothing left to consume asks the user.
- Empty Enter repeats the last completed command; `NoHistory` commands are not repeated.
- `Escape`, `ESC` and `CANCEL` cancel the active command.
- A keyword of the active prompt always beats a command name, which is what keeps a value like
  `Z 1 2` at a filter prompt from being taken as `ZOOM`.
- At a keyword-only prompt a known command name starts that command — how menus and toolbars
  issue commands mid-conversation.
- An apostrophe runs a transparent command from inside another one (`'STATUS`), the only
  unambiguous way in at a prompt that accepts arbitrary text.
- Nested scripts run before their caller continues; blank lines accept pending defaults. Unknown commands and invalid numeric answers stop a script. A run is bounded to 100,000 deferred lines.
- Commands publish `CommandStarted`, `CommandEnded`, `CommandCancelled` and `CommandFailed`.
- Only one modal command is active at a time.

## The command table

`CommandRuntime` builds a `CommandDescriptor` per command: global name, aliases, flags, group,
scope, summary, syntax and the implementing method. It is the single source behind `HELP`,
`COMMANDS`, autocomplete, the menu, and the coverage report. Duplicate names or aliases fail at
registration. `COMMANDS` prints the complete command name, aliases, scope and usage directly
from that table; it is the authoritative inventory, not a second hand-maintained list.

`CommandScope` states what a command needs — `Application`, `Viewer` or `Document` — and
`CommandGroup` orders the help and names the menu section it belongs to. Scope is enforced
before a coroutine starts: a `Document` command reports in English that an open point cloud is
required instead of entering a half-valid prompt.

## System variables

`SystemVariableTable` names the viewer's state. A variable stores nothing: it is a reader and
a writer pointing at the field that already exists, so it cannot drift from what the viewer is
actually doing. `SETVAR` and `GETVAR` read and write it, `SETVAR ? *` lists it, and the
convenience commands (`POINTSIZE`, `COLORBY`, `PROJECTION`) write through the same setters.

Registered today: `PDSIZE`, `LINEWIDTH`, `LINETYPE`, `PERSPECTIVE`, `COLORSOURCE`, `VPORTLAYOUT`, `VIEWNAME`,
`SELMODE`, `SELTOOL`, `CLABEL`, `CINSTANCE`, `PTMAX`, `PTRESIDENT`, `RENDERBACKEND`,
`SOURCENAME`, `LOADEDPOINTS`, `VISIBLEPOINTS`, `FPS`, `LABELCOUNT`.

`SETVAR LINEWIDTH 2.5` sets the screen width of drawing polylines in pixels (0.1–32,
default 2). `SETVAR LINETYPE DashDot` selects a pattern. Choices are `Solid` (default),
`Dashed`, `Dotted`, `DashDot` and `DashDotDot`. These session settings affect existing
and new polylines. They leave the survey geometry, PLINE widths and exported coordinates
unchanged. The cursor preview keeps its own dashed pattern.

## Undo

`UndoManager` groups a command's changes into one reversible step. The dispatcher opens a mark
on `CommandStarted`, commits it on `CommandEnded`, and rolls it back on `CommandCancelled` and
`CommandFailed`. A command flagged `NoUndoMarker` opens no mark, so stepping back never lands
on a `ZOOM`.

`UNDO` takes a count, `Mark` and `Back`; `REDO` reapplies. Label changes report themselves
through `LabelManager.ActionRecorded`, so a labelling command is a single undo step.

## Scripts

`SCRIPT <path>` runs a file of commands, one per line, `;` starting a comment. A command
cannot start another while it is itself active, so `SCRIPT` queues its lines with
`Editor.RunAfter` and the runtime runs them once the command returns. A line that fails or
cancels stops the rest.

## Using the command line

The dock and the floating window share one input and transcript. In Avalonia, use
Ctrl+9 on Windows or ⌘9 on macOS to show or hide the command line. The Window menu
also offers Float and Dock. F1 runs `HELP`. F2 opens the full history.

| Action | Result |
| --- | --- |
| Type a name or alias | Exact matches come first, followed by prefixes and matches inside names. A faint suffix previews the completion. |
| Ctrl+Space or the dock's command icon | Browse commands and variables, or the options of the active prompt. |
| Tab / Shift+Tab | Insert the first or last match, then cycle through the list. |
| Up / Down | Highlight a suggestion without changing the query. With the list closed, recall input history. |
| Click an option or suggestion | Submit it once and continue at the next question. |
| Enter | Accept a highlighted choice or the typed answer. At an empty prompt, use its default. |
| Esc | Dismiss the list first, then cancel the command or clear the idle input. |

Uppercase letters in an option form its shortcut. For example, `VIEW R` selects Right,
`VIEW RE` restores a named view, and `PLINE` in Arc mode accepts `CE` for center and
`CL` for close. Lowercase input works too. At prompts for numbers, coordinates or
options, Space accepts a complete keyword or its shortcut. For example, at
`FILTER I`, type `B` and Space to go back, or enter a range such as `10 80`.
Enter accepts a suggested prefix such as `ba` for Back. In paths and label names,
Space stays literal. Use Enter for an exact shortcut or click the desired option.

Use Tab, an arrow key or a click to choose a match from inside a name. Typing
`SETVAR` or `GETVAR` brings up variable names at the next prompt. While entering
an answer, use an apostrophe to search for transparent commands, such as `'STATUS`.

## Menus and shells

There is one interpreter. A shell adds no commands, implements none of its own, and
intercepts nothing on its way to the runtime: what it contributes is the platform's UI.

`CommandMenu` is the single menu definition. Every entry is a command string, so a menu can
only do what the user could type. The Avalonia shell projects it into a native or classic
menu; the full-screen ImGui shell renders it as a menu bar.

What a shell does contribute:

- **A file dialog** when a command asks for a path. Avalonia opens the platform picker
  for a path-only prompt. When the prompt also offers options such as Default or
  Transfer, the Browse button opens the picker. Typed paths work in both cases.
- **Windows for viewer state that asks to be shown.** `LABELS` and `HISTORY` set a flag on the
  viewer; the shell opens and closes its own windows to match, and closing one by hand issues
  the command that turns the flag off. The viewer stays the only writer.
- **A place to print output nobody submitted.** A load finishing, or a viewport pick answering
  a prompt, arrives through `ICommandOutputSource.OutputProduced` and is echoed on the command
  line like a typed answer.

`OPEN` reads on a background thread and uploads on the next frame, so it returns immediately
and no shell needs a loading path of its own to stay responsive. `ViewerStatusSnapshot`
carries the progress for the status bar.

## Keeping it honest

`Source/CloudScope.CommandChecks` runs without a display:

```bash
dotnet run --project Source/CloudScope.CommandChecks
```

It checks that every command declares a summary and syntax, that all commands are reachable
from the menu and that menu and ribbon presets supply valid arguments. It also checks prompts, inline arguments,
keyword abbreviations and defaults, invalid keywords re-asking, cancellation unwinding the
command body, transparency, repeat, deferred lines, system variables and undo.

`dotnet run --project Source/CloudScope.UiChecks` drives the Avalonia shell with headless
keyboard and mouse input, including popup selections, viewport picks and window changes.

It also prints the coverage report (`COVERAGE` in the viewer): it reads the IL of every
command — following the compiler's iterator state machine and the command classes' own
helpers — and lists the public `ViewerController` members no command reaches. Continuous
gestures and frame plumbing are excluded by name, because a gesture is input, not a command.
The report currently shows full coverage, and a new viewer capability that no command reaches
will show up there rather than waiting to be noticed.
