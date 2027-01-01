# Nelian.Forms

The WinForms workflow (place a control, double-click it, write the code) for modern-looking C# desktop apps.
A form is described in a `*.pui.json` file and its events are written in C# in a `partial` class of the same name.
The window is a lightweight system WebView ([Photino](https://github.com/tryphotino/photino.NET)), but you never write
HTML, message names or bridge code: a source generator produces all of that.

```
LoginForm.pui.json   the design: controls, layout, style, animations, event -> handler names
LoginForm.cs         your code (a partial class). Tools only ever add missing handlers here.
(at build time)      LoginForm.pui.g.cs: control fields, the embedded schema, event routing. Not written to disk.
```

Prefer a visual designer? [Cheren's IDE](https://github.com/igYwix/Cherens-IDE) edits these files with drag and drop,
a Properties panel and a code editor with IntelliSense.

> **Status:** early (0.x), developed and tested on Windows 10/11. macOS and Linux build through Photino but have not
> been tested yet.

## Contents

[Getting started](#getting-started) · [Schema](#schema) · [Controls](#controls) · [Layout](#layout) ·
[Appearance](#appearance) · [Code](#code) · [Data binding](#data-binding) · [Windows and dialogs](#windows-and-dialogs) ·
[App shell](#app-shell) · [User controls](#user-controls) · [Command line](#command-line) ·
[Diagnostics](#diagnostics) · [Hot reload](#hot-reload) · [Repository](#repository)

## Getting started

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The easiest way is
[Cheren's IDE](https://github.com/igYwix/Cherens-IDE), which comes with the package: File → New project.

From the command line, the packages are not on nuget.org yet, so build them from this repository first:

```powershell
git clone https://github.com/igYwix/Nelian.Forms
cd Nelian.Forms
dotnet pack Nelian.Forms.slnx -c Release -o packages
dotnet tool install -g nforms --add-source packages

nforms new-project MyApp --dir .. --source packages
dotnet run --project ../MyApp
```

`new-project` creates the folder, the `.csproj`, `Program.cs`, `MainForm` and `assets/`. `--source` writes the package
folder into the project's `nuget.config`. To add a form to an existing project: `nforms new MyApp.SettingsForm --dir .`

```csharp
using Nelian.Forms;

internal static class Program
{
    [STAThread]
    private static void Main() => Application.Run(new MainForm());
}
```

## Schema

```jsonc
{
  "form": "MyApp.LoginForm",          // full name of the partial class
  "title": "Sign in",
  "width": 440, "height": 520,        // client area (DIP)
  "minWidth": 360, "minHeight": 460, "resizable": true,
  "theme": "system",                  // system | light | dark
  "accent": "#6F5FD0",
  "acceptButton": "btnLogin", "cancelButton": "btnCancel",          // Enter / Esc
  "icon": "assets/app.ico",
  "events": { "Load": "OnFormLoad", "Closing": "OnFormClosing" },
  "controls": [
    { "id": "btnLogin", "type": "Button", "text": "Sign in", "variant": "accent",
      "x": 24, "y": 460, "width": 392, "height": 36, "anchor": "bottom,left,right",
      "style":  { "fontWeight": 600 },
      "states": { "hover": { "background": "#7d6ee0" } },
      "animations": [ { "on": "mount", "preset": "fadeUp", "delay": 80 } ],
      "events": { "Click": { "handler": "OnLoginClick", "busy": true } } }
  ]
}
```

`//` and `/* */` comments are allowed.

**Form events:** Load, Shown, Closing, Closed, KeyDown, Resize, DragDrop.

**Other form properties:**

- `titleBar`: `system`, `custom` (no system title bar; border, shadow and snap stay) or `none` (borderless)
- `stylesheet`: one path or a list, relative to the app folder
- `startPosition`: `center`, or `manual` with `x` and `y`
- `minimizeBox`, `maximizeBox`, `showInTaskbar`, `opacity`, `allowDrop`

**`busy: true`** disables the control until the handler finishes (a button shows a spinner). If the handler takes longer
than `HandlerTimeout` (30 s by default) the page is unlocked and `e.Cancellation` is cancelled.

## Controls

The first event is the one a double-click binds.

**Containers and layout**

| Control | Properties | Events |
|---|---|---|
| `Panel` | `children`, `surface` (`card`/`none`), `autoScroll` | Click, DoubleClick |
| `GroupBox` | `children`, `autoScroll` (caption = `text`) | Click |
| `TabControl` | `children` (`TabPage` only), `selectedIndex`, `headerVisible`, `transition` (`fade`/`slide`/`drill`) | SelectedIndexChanged |
| `TabPage` | `children`, `autoScroll` | Enter |
| `StackPanel` | `children`, `orientation` (`vertical`/`horizontal`), `spacing`, `align`, `autoScroll`, `surface` | Click |
| `FlowLayoutPanel` | `children` (wraps), `spacing`, `align`, `autoScroll`, `surface` | Click |
| `TableLayoutPanel` | `children`, `columns`/`rows` (CSS grid tracks: `"200px 1fr"`), `spacing`; on children `column`, `row`, `columnSpan`, `rowSpan` | Click |
| `SplitContainer` | two `SplitterPanel` children, `orientation`, `splitterDistance`, `fixedPanel`, `panel1MinSize`, `panel2MinSize`, `isSplitterFixed`, `panel1Collapsed`, `panel2Collapsed` | SplitterMoved |
| `Expander` | `children`, `expanded`, `description`, `icon` | Expanded, Collapsed |
| `Flyout` | `children`, `placement`; open it with `"flyout": "<id>"` on a control or `ShowAt(control)` | Opened, Closed |
| `SettingsCard` | `children` (the control on the right), `description`, `icon`, `clickable` | Click |

**Text and input**

| Control | Properties | Events |
|---|---|---|
| `Label` | `variant` (`body`/`title`/`subtitle`/`caption`/`error`), `wrap`, `markup` (`**bold**` in the text) | Click, DoubleClick |
| `LinkLabel` | | LinkClicked |
| `Button` | `variant` (`default`/`accent`/`subtle`), `dialogResult`, `icon`, `iconSize`, `badge`, `image`, `imageAlign` | Click |
| `TextBox` | `placeholder`, `password`, `readOnly`, `maxLength`, `multiline` | TextChanged, Submit (Enter; Ctrl+Enter when multiline), Enter, Leave |
| `MaskedTextBox` | `mask` (`0 9 # L ? A a & C`), `promptChar`, `readOnly`, `placeholder` | TextChanged, MaskInputRejected, Enter, Leave |
| `RichTextBox` | `readOnly`, `wordWrap`; `AppendText(text, color, bold)`, `MaxLines` in code | TextChanged |
| `CheckBox` | `checked` | CheckedChanged |
| `ToggleSwitch` | `checked`, `onText`, `offText` | CheckedChanged |
| `RadioButton` | `checked`, `group` (empty = one group per container) | CheckedChanged |
| `ComboBox` | `items`, `selectedIndex`, `placeholder` | SelectedIndexChanged |
| `ListBox` | `items`, `selectedIndex`, `multiSelect` | SelectedIndexChanged, DoubleClick |
| `CheckedListBox` | `items`, `selectedIndex`, `checkedIndices` | ItemCheck, SelectedIndexChanged, DoubleClick |
| `NumericUpDown` | `value`, `minimum`, `maximum`, `increment`, `decimals` | ValueChanged |
| `TrackBar` | `value`, `minimum`, `maximum`, `step` | ValueChanged |
| `DateTimePicker` | `value` (`2026-12-31`), `format` (`date`/`time`/`datetime`), `minDate`, `maxDate` | ValueChanged |
| `MonthCalendar` | `value`, `minDate`, `maxDate`, `boldedDates` | DateChanged |

**Data and display**

| Control | Properties | Events |
|---|---|---|
| `DataGrid` | `columns` (`[{ "header": "Name", "width": 160 }]`), `rows`, `multiSelect`, `readOnly` (`false` = editable cells) | SelectionChanged, CellDoubleClick, CellValueChanged |
| `TreeView` | `nodes` (`[{ "text", "icon", "expanded", "children" }]`), `showLines`, `fullRowSelect` | AfterSelect, NodeDoubleClick, AfterExpand, AfterCollapse |
| `ListView` | `view` (`details`/`list`/`largeIcon`/`tile`), `columns`, `items` (`[{ "text", "subItems", "icon" }]`), `multiSelect`, `gridLines` | SelectedIndexChanged, ItemActivate, ColumnClick |
| `PictureBox` | `image` (path in the app folder, `https:` or `data:`), `sizeMode` (`zoom`/`stretch`/`cover`/`center`/`normal`) | Click, DoubleClick |
| `ProgressBar` | `value`, `minimum`, `maximum`, `marquee` | |
| `ProgressRing` | `active`, `size` | |
| `InfoBar` | `severity` (`info`/`success`/`warning`/`error`), `title`, `closable` | Closed |
| `HtmlView` | `html` or `src`: your own HTML, canvas or video, with messages to and from C# | Message, Loaded |

**Navigation, menus and bars**

| Control | Properties | Events |
|---|---|---|
| `NavigationView` | `children` (`NavigationItem` only), `selectedIndex`, `compact` | SelectionChanged |
| `NavigationItem` | `icon`, `footer`, `badge` | Click |
| `MenuStrip` | `children` (`MenuItem`) | |
| `ContextMenu` | `children` (`MenuItem`, `MenuSeparator`); attach it with `"contextMenu": "<id>"` | Opening |
| `MenuItem` | `children` (submenu), `shortcut` (`Ctrl+S`), `checked` | Click |
| `ToolStrip`, `StatusStrip` | `children` (`ToolStripButton`, `ToolStripSeparator`, `StatusLabel`, small controls) | |
| `ToolStripButton` | `icon`, `displayStyle` (`iconAndText`/`icon`/`text`), `checked`, `checkOnClick` | Click, CheckedChanged |
| `StatusLabel` | `icon`, `spring` (takes the free space) | Click |
| `WindowButtons` | `minimize`, `maximize` (the buttons of a custom title bar) | |

**Components** (nothing on the form itself)

| Component | Properties | Events |
|---|---|---|
| `Timer` | `interval` (ms), `enabled` | Tick |
| `ErrorProvider` | `SetError(control, "message")` in code | |
| `NotifyIcon` (Windows) | `icon`, `text`, `visible`, `contextMenu` | Click, DoubleClick, BalloonTipClicked |

**Every control** also takes `id`, `x`, `y`, `width`, `height`, `anchor`, `dock`, `text`, `enabled`, `visible`,
`tooltip`, `tabIndex`, `className`, `dragRegion`, `contextMenu`, `flyout`, `allowDrop`, `style`, `states`, `animations`,
`events` and the [appearance](#appearance) properties.

**Every visible control** raises `MouseDown`, `MouseUp`, `MouseMove` (at most once a frame), `MouseWheel`, `MouseEnter`,
`MouseLeave`, `KeyDown`, `KeyUp`, `Validating` (`e.Cancel = true` keeps the focus), `Validated` and `DragDrop`. The page
only sends events somebody listens to. An event on a child control does not reach its container, as in WinForms.

Long lists stay fast: DataGrid creates only the visible rows after 300, and ListBox, TreeView and ListView skip rows that
are off screen.

## Layout

- Absolute position plus `anchor` (`top`, `bottom`, `left`, `right`), as in WinForms: left+right stretches, right alone
  sticks to the right, none keeps the relative position. Children are placed relative to their container.
- `dock` (`top`/`bottom`/`left`/`right`/`fill`) in document order: the first one docked is the outermost, `fill` takes
  the rest.
- `StackPanel`, `FlowLayoutPanel` and `TableLayoutPanel` place their children themselves.
- A control without a size is measured at first layout; right and bottom anchors still work.
- Relative paths (`image`, `icon`...) are read from the app folder, so copy the files to the output:
  `<Content Include="assets\**" CopyToOutputDirectory="PreserveNewest" />`

## Appearance

| Schema | C# | Value |
|---|---|---|
| `foreColor`, `backColor` | `ForeColor`, `BackColor` | Any CSS colour; `null` in code goes back to the schema's value |
| `backgroundImage`, `backgroundImageLayout` | `BackgroundImage`, `BackgroundImageLayout` | A path such as `assets/bg.png`; `tile` (default), `none`, `center`, `stretch`, `zoom` |
| `font` | `Font` | `{ "family": "Segoe UI", "size": 14, "bold": true }`, also `italic`, `underline`, `strikeout`; missing parts follow the theme |
| `borderStyle`, `borderColor` | `BorderStyle`, `BorderColor` | `none`, `fixedSingle`, `fixed3D`; empty = the control's own border |
| `textAlign` | `TextAlign` | `left`, `center`, `right` |
| `padding` | `Padding` | A number (px) or a CSS value |
| `opacity` | `Opacity` | 0 to 1 |
| `image`, `imageAlign` (Button) | `Image`, `ImageAlign` | An image beside the text: `left`, `right`, `top`, `bottom` |

For anything beyond that:

- **`style`** takes CSS properties (camelCase or kebab-case, numbers are px) and is applied last. **`states`** does the
  same for `hover`, `pressed`, `focus`, `disabled` and `checked`.
- **`animations`**: `on` is `mount`, `click`, `focus`, `show` or `hide`; `preset` is `fadeIn`, `fadeUp`, `fadeDown`,
  `slideLeft`, `slideRight`, `scaleIn`, `shake`, `pulse`, or give your own `keyframes`. Also `duration`, `delay`,
  `easing`, `iterations`. Nothing plays when the system asks for reduced motion.
- **Theme** in code: `SetTheme("light" | "dark" | "system")`, `Accent = "#6F5FD0"`, `SetCssVariable("--nf-radius", "8px")`.

## Code

```csharp
public partial class LoginForm
{
    private async Task OnLoginClick(UiEventArgs e)
    {
        lblStatus.Text = "Checking...";
        var ok = await auth.LoginAsync(txtUser.Text, txtPass.Text, e.Cancellation);
        if (!ok) { txtPass.Animate("shake"); txtPass.Focus(); }
    }
}
```

- Every control is a typed field (`btnLogin`, `txtUser`...). Properties can be set from any thread, and code after an
  `await` is back on the UI thread.
- What the user typed is already in C# (`txtUser.Text`, `chkRemember.Checked`). `TextChanged` and `CheckedChanged` also
  fire for changes made in code, as in WinForms.
- Handler signatures: `void X()`, `void X(UiEventArgs e)`, `Task X(UiEventArgs e)` or `ValueTask`. Closing takes
  `FormClosingEventArgs` and must be synchronous. Plain C# events work too: `btnLogin.Click += ...`.
- An exception in a handler goes to `Form.HandlerError`; Debug builds also show it at the bottom of the window.
- Collections stay in sync with the page: `cmbColor.Items.Add("Blue")`, `grid.Rows.Add("Ada", 36, true)`. Many changes in
  one handler are sent as one update.
- Trees and lists work like their WinForms counterparts: `tree.Nodes.Add("Folder").Nodes.Add("Child")`, `node.Tag`,
  `node.Expand()`, `tree.SelectedNode`, `list.Items.Add("name", "2 KB")`, `BeginUpdate()`/`EndUpdate()`. To fill a folder
  when it opens, add a placeholder child and handle `AfterExpand` (`samples/Explorer`).
- Controls can be created at run time: `pnl.Controls.Add(new Button("btnSave") { Text = "Save", X = 16, Y = 16 })`,
  `Remove`, `Clear`, `BringToFront()`, `SendToBack()`.
- Files dropped on a control or form with `"allowDrop": true` arrive in `DragDrop` (`e.Files`: name, size,
  `ReadAllBytesAsync`, `ReadAllTextAsync`, `SaveAsAsync`). The page does not give the file's path.
- `Clipboard.GetText()` / `Clipboard.SetText(...)`.

## Data binding

- ComboBox and ListBox: `DataSource` (List, ObservableCollection, BindingList, DataTable), `DisplayMember`,
  `ValueMember`, `SelectedValue`, `SelectedDataItem`.
- DataGrid: `DataSource`, with columns from the item's properties or from `"property"` in the schema's columns. Changes
  in the list and its items are followed. With `"readOnly": false`, edits (double-click or F2) are written back to the
  object.
- Two-way binding of a property: `txtName.DataBindings.Add("Text", person, "Name")` (INotifyPropertyChanged).

## Windows and dialogs

```csharp
var result = await new AboutForm().ShowDialogAsync(this);   // modal: the owner is locked, returns a DialogResult
new LogForm().Show(this);                                   // modeless
if (await MessageBox.ShowAsync(this, "Delete it?", "Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) { ... }
var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg|All files|*.*" };
if (dlg.ShowDialog(this) == DialogResult.OK) picLogo.Image = new Uri(dlg.FileName).AbsoluteUri;
```

- `Button.DialogResult` closes a modal form with that result; the window's X returns `Cancel`.
- MessageBox is drawn inside the window, with button texts in the UI culture (English and Turkish, change them with
  `MessageBox.ButtonText`).
- Also: `SaveFileDialog`, `FolderBrowserDialog`, `ColorDialog`, `FontDialog`.
- `Form.KeyDown` (`e.Shortcut == "Ctrl+S"`), `Form.Resize` + `ClientSize`, `WindowState`, `Bounds`, `TopMost`, `Hide()`,
  `Activate()`, `Flash()`, `ShowToast(text, severity)`.
- `Application.OpenForms`, and `Application.Exit()`, which asks every form's `Closing` first (`TryExit()` returns whether
  the app really exits).
- The window behaves like a desktop app: browser shortcuts, zoom and navigation are off, and DevTools is available in
  Debug builds only.

## App shell

For apps with their own title bar, a navigation rail and settings pages (`samples/Shell`):

```jsonc
{ "titleBar": "custom", "stylesheet": "assets/app.css",
  "controls": [
    { "id": "bar", "type": "Panel", "dock": "top", "height": 36, "dragRegion": true, "children": [
      { "id": "winButtons", "type": "WindowButtons", "dock": "right" } ] },
    { "id": "nav", "type": "NavigationView", "dock": "left", "compact": true,
      "events": { "SelectionChanged": "OnNav" }, "children": [
      { "id": "navHome", "type": "NavigationItem", "text": "@Nav.Home", "icon": "\uE80F" },
      { "id": "navLogs", "type": "NavigationItem", "text": "@Nav.Logs", "footer": true, "badge": "3" } ] },
    { "id": "pages", "type": "TabControl", "dock": "fill", "headerVisible": false, "children": [ ... ] } ] }
```

- **Title bar:** with `titleBar: custom`, a control with `dragRegion: true` moves the window and a double-click maximizes
  it. On Windows the border, shadow, snap and edge resizing stay. On macOS the traffic lights stay and
  `--nf-caption-inset` is the space to leave for them.
- **Localisation:** texts such as `"@Main.Home"` are looked up through `Application.Strings` (key → text); `@@` is a
  plain `@`. Set `Application.Language = "en"` or call `form.Relocalize()` to redraw in another language without losing
  state.
- **Files:** `Application.MapFolder("user", dataDir)` makes `user/wallpaper.png` usable in images and HtmlView.
- **HtmlView:** in the page, `nelian.post(obj)` raises `Message` in C# (`e.As<T>()`); `html.PostMessage(obj)` in C#
  arrives at `nelian.onMessage(fn)`.

## User controls

A reusable part with its own `ProfileCard.pui.json` (`"userControl": "MyApp.ProfileCard"`, `width`, `height`, `controls`,
`events: { "Load": "OnLoad" }`) and `public partial class ProfileCard`. Place it on a form with
`{ "id": "card1", "type": "ProfileCard" }` and you get a `ProfileCard card1` field. The controls inside are ProfileCard's
own fields and raise ProfileCard's own handlers, so two cards never clash.

## Command line

```powershell
nforms bind LoginForm.pui.json btnLogin --open
```

does what a double-click does in a designer:

1. writes `"events": { "Click": "OnLoginClick" }` into the schema (only that line changes),
2. adds an empty handler to `LoginForm.cs` if there is none; existing code is never touched,
3. opens the editor at that line: VS Code, Rider, Visual Studio, Notepad++ or
   `NFORMS_EDITOR="subl {file}:{line}:{col}"`.

`nforms check <file.pui.json>` validates schemas with the same rules as the build; `nforms --help` lists the rest. The
same services are available as a library, `Nelian.Forms.Design`.

## Diagnostics

Reported at build time with the line and column in the schema file.

| Code | |
|---|---|
| NUI001 | Invalid JSON or schema value |
| NUI002 | The handler is missing in the partial class (warning) |
| NUI003 | No event uses a method that looks like a handler any more |
| NUI004 | Wrong handler signature |
| NUI005 | Duplicate control id |
| NUI006 | Unknown control type or event |
| NUI007 | Not a valid C# name |
| NUI008 | One handler for several events (info; an error if their argument types differ) |
| NUI009 | A control id clashes with a member of the class |
| NUI010 | Unknown property ("did you mean ...?") |
| NUI011 | The form class is not `partial` |
| NUI012 | A control in the wrong container (a TabPage outside a TabControl...) |
| NUI013 | `acceptButton`/`cancelButton` does not name a Button |

## Hot reload

In Debug builds a running window watches its `*.pui.json`: save it and layout, styles and animations change at once, while
values set in code or typed by the user stay. A schema with errors is not loaded and the reason is written to the console.
Controls added by code stay, and forms in an `EmbeddedHost` reload too. New controls get their C# fields at the next build. `NELIAN_FORMS_HOTRELOAD=0` turns it off; Release builds do not have it.

## Repository

| Folder | |
|---|---|
| `src/Nelian.Forms` | The runtime: windows, controls, and the page side in `Runtime/` |
| `src/Nelian.Forms.Generator` | The source generator; the schema rules in `Shared/` are used everywhere |
| `src/Nelian.Forms.Design` | Schema editing, handler stubs, opening editors |
| `src/nforms` | The command-line tool |
| `samples/LoginDemo` | A sign-in form |
| `samples/Gallery` | Common controls, menus, tabs, a table, a modal window |
| `samples/Showcase` | Run-time controls, data binding, dialogs, drag and drop |
| `samples/Shell` | Custom title bar, navigation, settings cards, HtmlView, localisation |
| `samples/Explorer` | A file explorer: TreeView, ListView, SplitContainer, ToolStrip, StatusStrip |
| `tests/Nelian.Forms.Tests` | Generator, runtime and design tests |

```powershell
dotnet run --project samples/Gallery
dotnet test tests/Nelian.Forms.Tests
```

## License

[Mozilla Public License 2.0](LICENSE). You can use Nelian.Forms in any app, open or closed source. If you distribute
changed versions of its files, those files must stay open under the same license. The project and form files that
`nforms` creates for you, and the code generated from your forms, are yours to use as you like.
