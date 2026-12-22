// Shared by Nelian.Forms.Generator (netstandard2.0) and Nelian.Forms.Design (linked source).
// The schema rules live here once, so the build, `nforms check` and Cheren IDE agree.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nelian.Forms.Schema
{
    internal sealed class ControlKind
    {
        public string Name { get; }
        /// <summary>Its own events plus, for on-screen controls, the mouse and key events every control has.</summary>
        public string[] Events => CommonEvents && Visual ? OwnEvents.Concat(Catalog.CommonEvents.Where(e => Array.IndexOf(OwnEvents, e) < 0)).ToArray() : OwnEvents;
        /// <summary>The events that are this control's own (the double-click default is one of these).</summary>
        public string[] OwnEvents { get; }
        /// <summary>False for items drawn by their parent (menu items, nav items): no mouse/key events of their own.</summary>
        public bool CommonEvents { get; set; } = true;
        public string[] Properties { get; }
        public bool IsContainer { get; }
        /// <summary>Only these child types are allowed (null = any visual control).</summary>
        public string[]? Children { get; set; }
        /// <summary>Only allowed inside these container types (null = anywhere).</summary>
        public string[]? Parents { get; set; }
        /// <summary>False for components that have no on-screen control (Timer).</summary>
        public bool Visual { get; set; } = true;
        /// <summary>Event-args type the handler may take (full name, without global::).</summary>
        public Dictionary<string, string> EventArgs { get; }

        public ControlKind(string name, bool container, string[] events, string[] props, Dictionary<string, string>? args = null)
        {
            Name = name;
            IsContainer = container;
            OwnEvents = events;
            Properties = props;
            EventArgs = args ?? new Dictionary<string, string>();
        }

        public string ArgsFor(string evt) => EventArgs.TryGetValue(evt, out var t) ? t
            : Array.IndexOf(OwnEvents, evt) < 0 && evt.StartsWith("Mouse", StringComparison.Ordinal) ? "Nelian.Forms.MouseEventArgs"
            : Array.IndexOf(OwnEvents, evt) < 0 && (evt == "KeyDown" || evt == "KeyUp") ? "Nelian.Forms.KeyEventArgs"
            : Array.IndexOf(OwnEvents, evt) < 0 && evt == "Validating" ? "Nelian.Forms.ValidatingEventArgs"
            : Array.IndexOf(OwnEvents, evt) < 0 && evt == "DragDrop" ? "Nelian.Forms.FileDropEventArgs"
            : "Nelian.Forms.UiEventArgs";
    }

    internal static class Catalog
    {
        public static readonly string[] CommonProperties =
        {
            "id", "type", "x", "y", "width", "height", "anchor", "dock", "text", "enabled", "visible",
            "tooltip", "className", "style", "states", "animations", "events", "tabIndex",
            // layout panels place children by these; containers can be window drag areas; right-click menu
            "column", "row", "columnSpan", "rowSpan", "dragRegion", "contextMenu", "allowDrop", "flyout",
            // appearance (WinForms ForeColor, BackColor, BackgroundImage(Layout), Font, BorderStyle...)
            "foreColor", "backColor", "backgroundImage", "backgroundImageLayout", "font", "borderStyle", "borderColor", "textAlign", "padding", "opacity",
        };

        /// <summary>The appearance properties a form (and a user control's top level) takes.</summary>
        public static readonly string[] RootLook = { "foreColor", "backColor", "backgroundImage", "backgroundImageLayout", "font" };

        public static readonly string[] ImageLayouts = { "none", "tile", "center", "stretch", "zoom" };
        public static readonly string[] BorderStyles = { "none", "fixedSingle", "fixed3D" };
        public static readonly string[] TextAligns = { "left", "center", "right" };
        public static readonly string[] ImageAligns = { "left", "right", "top", "bottom" };
        public static readonly string[] FontKeys = { "family", "size", "bold", "italic", "underline", "strikeout" };

        private static readonly string[] Range = { "value", "minimum", "maximum" };

        /// <summary>Every on-screen control raises these (WinForms' Control events); sent only when handled.</summary>
        public static readonly string[] CommonEvents = { "MouseDown", "MouseUp", "MouseMove", "MouseWheel", "MouseEnter", "MouseLeave", "KeyDown", "KeyUp", "Validating", "Validated", "DragDrop" };

        public static readonly ControlKind[] Kinds =
        {
            // containers
            new ControlKind("Panel", true, new[] { "Click", "DoubleClick" }, new[] { "children", "surface", "padding", "autoScroll" }),
            new ControlKind("GroupBox", true, new[] { "Click" }, new[] { "children", "autoScroll" }),
            new ControlKind("TabControl", true, new[] { "SelectedIndexChanged" }, new[] { "children", "selectedIndex", "headerVisible", "transition" }) { Children = new[] { "TabPage" } },
            new ControlKind("TabPage", true, new[] { "Enter" }, new[] { "children", "autoScroll", "padding" }) { Parents = new[] { "TabControl" } },
            // layout panels: children flow instead of x/y
            new ControlKind("StackPanel", true, new[] { "Click" }, new[] { "children", "orientation", "spacing", "padding", "align", "autoScroll", "surface" }),
            new ControlKind("FlowLayoutPanel", true, new[] { "Click" }, new[] { "children", "spacing", "padding", "align", "autoScroll", "surface" }),
            new ControlKind("TableLayoutPanel", true, new[] { "Click" }, new[] { "children", "columns", "rows", "spacing", "padding", "autoScroll", "surface" }),
            new ControlKind("Expander", true, new[] { "Expanded", "Collapsed" }, new[] { "children", "expanded", "description", "icon", "padding", "autoScroll" }),
            new ControlKind("Flyout", true, new[] { "Opened", "Closed" }, new[] { "children", "placement", "padding" }),
            new ControlKind("SettingsCard", true, new[] { "Click" }, new[] { "children", "description", "icon", "clickable" }),
            new ControlKind("NavigationView", true, new[] { "SelectionChanged" }, new[] { "children", "selectedIndex", "compact" }) { Children = new[] { "NavigationItem" } },
            new ControlKind("NavigationItem", false, new[] { "Click" }, new[] { "icon", "footer", "badge" }) { Parents = new[] { "NavigationView" }, CommonEvents = false },
            // text
            new ControlKind("Label", false, new[] { "Click", "DoubleClick" }, new[] { "variant", "wrap", "textAlign", "markup" }),
            new ControlKind("LinkLabel", false, new[] { "LinkClicked" }, new[] { "textAlign" }),
            // input
            new ControlKind("Button", false, new[] { "Click" }, new[] { "variant", "dialogResult", "icon", "iconSize", "badge", "image", "imageAlign" }),
            new ControlKind("TextBox", false, new[] { "TextChanged", "Submit", "Enter", "Leave" }, new[] { "placeholder", "password", "readOnly", "maxLength", "multiline" }),
            new ControlKind("CheckBox", false, new[] { "CheckedChanged" }, new[] { "checked" }),
            new ControlKind("ToggleSwitch", false, new[] { "CheckedChanged" }, new[] { "checked", "onText", "offText" }),
            new ControlKind("RadioButton", false, new[] { "CheckedChanged" }, new[] { "checked", "group" }),
            new ControlKind("ComboBox", false, new[] { "SelectedIndexChanged" }, new[] { "items", "selectedIndex", "placeholder" }),
            new ControlKind("ListBox", false, new[] { "SelectedIndexChanged", "DoubleClick" }, new[] { "items", "selectedIndex", "multiSelect" }),
            new ControlKind("NumericUpDown", false, new[] { "ValueChanged" }, Range.Concat(new[] { "increment", "decimals" }).ToArray()),
            new ControlKind("TrackBar", false, new[] { "ValueChanged" }, Range.Concat(new[] { "step" }).ToArray()),
            new ControlKind("DateTimePicker", false, new[] { "ValueChanged" }, new[] { "value", "format", "minDate", "maxDate" }),
            // display
            new ControlKind("ProgressBar", false, new string[0], Range.Concat(new[] { "marquee" }).ToArray()),
            new ControlKind("ProgressRing", false, new string[0], new[] { "active", "size" }),
            new ControlKind("InfoBar", false, new[] { "Closed" }, new[] { "severity", "title", "closable" }),
            new ControlKind("HtmlView", false, new[] { "Message", "Loaded" }, new[] { "html", "src" },
                new Dictionary<string, string> { ["Message"] = "Nelian.Forms.HtmlMessageEventArgs" }),
            new ControlKind("WindowButtons", false, new string[0], new[] { "minimize", "maximize" }),
            new ControlKind("PictureBox", false, new[] { "Click", "DoubleClick" }, new[] { "image", "sizeMode" }),
            new ControlKind("DataGrid", false, new[] { "SelectionChanged", "CellDoubleClick", "CellValueChanged" }, new[] { "columns", "rows", "multiSelect", "readOnly" },
                new Dictionary<string, string> { ["CellDoubleClick"] = "Nelian.Forms.DataGridCellEventArgs", ["CellValueChanged"] = "Nelian.Forms.DataGridCellEventArgs" }),
            new ControlKind("TreeView", false, new[] { "AfterSelect", "NodeDoubleClick", "AfterExpand", "AfterCollapse" }, new[] { "nodes", "showLines", "fullRowSelect" },
                new Dictionary<string, string> { ["AfterSelect"] = "Nelian.Forms.TreeViewEventArgs", ["NodeDoubleClick"] = "Nelian.Forms.TreeViewEventArgs", ["AfterExpand"] = "Nelian.Forms.TreeViewEventArgs", ["AfterCollapse"] = "Nelian.Forms.TreeViewEventArgs" }),
            new ControlKind("ListView", false, new[] { "SelectedIndexChanged", "ItemActivate", "ColumnClick" }, new[] { "view", "columns", "items", "multiSelect", "gridLines" },
                new Dictionary<string, string> { ["ColumnClick"] = "Nelian.Forms.ColumnClickEventArgs" }),
            // split panes, tool and status bars
            new ControlKind("SplitContainer", true, new[] { "SplitterMoved" }, new[] { "children", "orientation", "splitterDistance", "fixedPanel", "panel1MinSize", "panel2MinSize", "isSplitterFixed", "panel1Collapsed", "panel2Collapsed" }) { Children = new[] { "SplitterPanel" } },
            new ControlKind("SplitterPanel", true, new string[0], new[] { "children", "autoScroll", "padding" }) { Parents = new[] { "SplitContainer" } },
            new ControlKind("ToolStrip", true, new string[0], new[] { "children" }),
            new ControlKind("StatusStrip", true, new string[0], new[] { "children" }),
            new ControlKind("ToolStripButton", false, new[] { "Click", "CheckedChanged" }, new[] { "icon", "displayStyle", "checked", "checkOnClick" }) { Parents = new[] { "ToolStrip", "StatusStrip" } },
            new ControlKind("ToolStripSeparator", false, new string[0], new string[0]) { Parents = new[] { "ToolStrip", "StatusStrip" }, CommonEvents = false },
            new ControlKind("StatusLabel", false, new[] { "Click" }, new[] { "icon", "spring" }) { Parents = new[] { "StatusStrip", "ToolStrip" } },
            new ControlKind("CheckedListBox", false, new[] { "ItemCheck", "SelectedIndexChanged", "DoubleClick" }, new[] { "items", "selectedIndex", "checkedIndices" },
                new Dictionary<string, string> { ["ItemCheck"] = "Nelian.Forms.ItemCheckEventArgs" }),
            new ControlKind("MaskedTextBox", false, new[] { "TextChanged", "MaskInputRejected", "Enter", "Leave" }, new[] { "mask", "promptChar", "readOnly", "placeholder" }),
            new ControlKind("MonthCalendar", false, new[] { "DateChanged" }, new[] { "value", "minDate", "maxDate", "boldedDates" }),
            new ControlKind("RichTextBox", false, new[] { "TextChanged" }, new[] { "readOnly", "wordWrap", "runs" }),
            new ControlKind("ErrorProvider", false, new string[0], new string[0]) { Visual = false },
            new ControlKind("NotifyIcon", false, new[] { "Click", "DoubleClick", "BalloonTipClicked" }, new[] { "icon", "text", "visible", "contextMenu" }) { Visual = false },
            // menus
            new ControlKind("MenuStrip", true, new string[0], new[] { "children" }) { Children = new[] { "MenuItem" } },
            new ControlKind("MenuItem", true, new[] { "Click" }, new[] { "children", "shortcut", "checked" }) { Parents = new[] { "MenuStrip", "MenuItem", "ContextMenu" }, Children = new[] { "MenuItem", "MenuSeparator" }, CommonEvents = false },
            new ControlKind("MenuSeparator", false, new string[0], new string[0]) { Parents = new[] { "MenuItem", "ContextMenu" }, CommonEvents = false },
            new ControlKind("ContextMenu", true, new[] { "Opening" }, new[] { "children" }) { Visual = false, Children = new[] { "MenuItem", "MenuSeparator" } },
            // components (no control on screen)
            new ControlKind("Timer", false, new[] { "Tick" }, new[] { "interval" }) { Visual = false },
        };

        public static readonly string[] FormProperties =
        {
            "$schema", "form", "title", "width", "height", "minWidth", "minHeight", "resizable",
            "theme", "accent", "style", "controls", "events", "icon", "acceptButton", "cancelButton",
            "titleBar", "stylesheet", "startPosition", "x", "y", "allowDrop", "minimizeBox", "maximizeBox", "showInTaskbar", "opacity", "transparent",
            "foreColor", "backColor", "backgroundImage", "backgroundImageLayout", "font",
        };

        public static readonly string[] FormEvents = { "Load", "Shown", "Closing", "Closed", "KeyDown", "Resize", "DragDrop" };

        /// <summary>Top level of a user control's *.pui.json ("userControl" instead of "form").</summary>
        public static readonly string[] UserControlProperties = { "$schema", "userControl", "width", "height", "style", "states", "anchor", "controls", "events", "foreColor", "backColor", "backgroundImage", "backgroundImageLayout", "font" };

        public static readonly string[] UserControlEvents = { "Load" };

        /// <summary>How a user control is checked where a form (or another user control) uses it.</summary>
        public static readonly ControlKind UserControlKind = new ControlKind("UserControl", false, new[] { "Click" }, new string[0]);

        public static string FormArgsFor(string evt) => evt switch
        {
            "Closing" => "Nelian.Forms.FormClosingEventArgs",
            "KeyDown" => "Nelian.Forms.KeyEventArgs",
            "DragDrop" => "Nelian.Forms.FileDropEventArgs",
            _ => "Nelian.Forms.UiEventArgs",
        };

        public static readonly string[] Docks = { "none", "top", "bottom", "left", "right", "fill" };

        public static readonly string[] AnimationTriggers = { "mount", "click", "focus", "show", "hide" };

        public static readonly string[] AnimationPresets =
        {
            "fadeIn", "fadeUp", "fadeDown", "slideLeft", "slideRight", "scaleIn", "shake", "pulse",
        };

        public static ControlKind? Find(string? type)
        {
            foreach (var k in Kinds)
                if (k.Name == type) return k;
            return null;
        }
    }

    internal enum Severity { Info, Warning, Error }

    internal sealed class SchemaDiagnostic
    {
        public string Id { get; }
        public string Message { get; }
        public Severity Severity { get; }
        public int Start { get; }
        public int End { get; }

        public SchemaDiagnostic(string id, Severity severity, string message, int start, int end)
        {
            Id = id; Severity = severity; Message = message; Start = start; End = end;
        }

        public override string ToString() => $"{Severity.ToString().ToLowerInvariant()} {Id}: {Message}";
    }

    /// <summary>Diagnostic ids. Listed in README.md, "Diagnostics".</summary>
    internal static class Ids
    {
        public const string InvalidSchema = "NUI001";
        public const string HandlerMissing = "NUI002";
        public const string OrphanHandler = "NUI003";
        public const string BadHandlerSignature = "NUI004";
        public const string DuplicateId = "NUI005";
        public const string UnknownTypeOrEvent = "NUI006";
        public const string BadIdentifier = "NUI007";
        public const string SharedHandler = "NUI008";
        public const string MemberCollision = "NUI009";
        public const string UnknownProperty = "NUI010";
        public const string NotPartial = "NUI011";
        public const string BadParent = "NUI012";
        public const string BadReference = "NUI013";
    }

    internal sealed class EventBinding
    {
        public string ControlId = "";       // "" = the form itself
        public string Event = "";
        public string Handler = "";
        public bool Busy;
        public string ArgsType = "Nelian.Forms.UiEventArgs";
        public int Start;
        public int End;
    }

    internal sealed class ControlInfo
    {
        public string Id = "";
        public string Type = "";
        /// <summary>For a user control instance: its C# class (full name); otherwise null.</summary>
        public string? UserControl;
        public int Start;
        public int End;
    }

    internal sealed class FormModel
    {
        public string FullName = "";
        public string Namespace = "";
        public string Name = "";
        public int FormNameStart;
        /// <summary>The file describes a UserControl ("userControl": "NS.Name"), not a Form.</summary>
        public bool IsUserControl;
        public int FormNameEnd;
        public List<ControlInfo> Controls = new List<ControlInfo>();
        public List<EventBinding> Events = new List<EventBinding>();
        public List<SchemaDiagnostic> Diagnostics = new List<SchemaDiagnostic>();

        public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
    }

    internal static class SchemaValidator
    {
        [ThreadStatic] private static IReadOnlyDictionary<string, string>? _userControls;
        /// <summary>
        /// userControls: user controls of the project, simple name and full name -> full name, so a form can
        /// place them ("type": "MyCard").
        /// </summary>
        public static FormModel Validate(string text, IReadOnlyDictionary<string, string>? userControls = null)
        {
            var model = new FormModel();
            _userControls = userControls;
            JsonNode root;
            try
            {
                root = JsonReader.Parse(text);
            }
            catch (JsonException ex)
            {
                model.Diagnostics.Add(new SchemaDiagnostic(Ids.InvalidSchema, Severity.Error, "Invalid JSON: " + ex.Message, ex.Position, Math.Min(ex.Position + 1, text.Length)));
                return model;
            }

            if (root.Kind != JsonKind.Object)
            {
                Error(model, Ids.InvalidSchema, "The schema must be a JSON object", root);
                return model;
            }

            model.IsUserControl = root["userControl"] != null && root["form"] == null;
            CheckUnknown(model, root, model.IsUserControl ? Catalog.UserControlProperties : Catalog.FormProperties, model.IsUserControl ? "user control" : "form");
            CheckLook(model, root);

            var form = model.IsUserControl ? root["userControl"] : root["form"];
            if (form == null || !form.IsString || string.IsNullOrWhiteSpace(form.Text))
            {
                Error(model, Ids.InvalidSchema, model.IsUserControl ? "\"userControl\" must name the C# class, e.g. \"MyApp.ProfileCard\""
                    : "\"form\" must name the C# class, e.g. \"MyApp.LoginForm\"", form ?? root);
            }
            else
            {
                string full = form.Text!.Trim();
                model.FullName = full;
                model.FormNameStart = form.Start;
                model.FormNameEnd = form.End;
                int dot = full.LastIndexOf('.');
                model.Namespace = dot < 0 ? "" : full.Substring(0, dot);
                model.Name = dot < 0 ? full : full.Substring(dot + 1);
                foreach (var part in full.Split('.'))
                    if (!Identifier.IsValid(part))
                    {
                        Error(model, Ids.BadIdentifier, $"\"{full}\" is not a valid C# type name", form);
                        break;
                    }
            }

            foreach (var key in new[] { "width", "height", "minWidth", "minHeight" })
                NumberField(model, root, key, 1, 20000);

            var events = root["events"];
            if (events != null)
                ReadEvents(model, events, "", model.IsUserControl ? Catalog.UserControlEvents : Catalog.FormEvents, null);

            var ids = new Dictionary<string, ControlInfo>(StringComparer.Ordinal);
            var controls = root["controls"];
            if (controls != null)
            {
                if (controls.Kind != JsonKind.Array)
                    Error(model, Ids.InvalidSchema, "\"controls\" must be an array", controls);
                else
                    foreach (var c in controls.Items!)
                        ReadControl(model, c, ids, null);
            }

            // acceptButton / cancelButton must name buttons.
            foreach (var key in new[] { "acceptButton", "cancelButton" })
            {
                var n = root[key];
                if (n == null) continue;
                var target = n.IsString ? model.Controls.FirstOrDefault(c => c.Id == n.Text) : null;
                if (target == null || target.Type != "Button")
                    model.Diagnostics.Add(new SchemaDiagnostic(Ids.BadReference, Severity.Warning, $"\"{key}\" must be the id of a Button in this form", n.Start, n.End));
            }

            // Shared handlers are legal (one method for several buttons), but worth knowing.
            foreach (var g in model.Events.GroupBy(e => e.Handler).Where(g => g.Count() > 1))
            {
                var first = g.First();
                if (g.Select(e => e.ArgsType).Distinct().Count() > 1)
                    foreach (var e in g.Skip(1))
                        model.Diagnostics.Add(new SchemaDiagnostic(Ids.SharedHandler, Severity.Error,
                            $"Handler '{e.Handler}' is bound to events with different argument types ({string.Join(", ", g.Select(x => Describe(x)))}); give one of them another name",
                            e.Start, e.End));
                else
                    foreach (var e in g.Skip(1))
                        model.Diagnostics.Add(new SchemaDiagnostic(Ids.SharedHandler, Severity.Info,
                            $"Handler '{e.Handler}' is shared by {string.Join(", ", g.Select(x => Describe(x)))}",
                            e.Start, e.End));
            }

            return model;
        }

        public static string Describe(EventBinding e) => (e.ControlId.Length == 0 ? "Form" : e.ControlId) + "." + e.Event;

        private static void ReadControl(FormModel model, JsonNode c, Dictionary<string, ControlInfo> ids, ControlKind? parent)
        {
            if (c.Kind != JsonKind.Object)
            {
                Error(model, Ids.InvalidSchema, "A control must be a JSON object", c);
                return;
            }

            var idNode = c["id"];
            var typeNode = c["type"];
            string? id = idNode?.IsString == true ? idNode.Text : null;
            string? type = typeNode?.IsString == true ? typeNode.Text : null;

            if (id == null)
            {
                Error(model, Ids.InvalidSchema, "Control is missing a string \"id\"", c);
                return;
            }
            if (!Identifier.IsValid(id))
            {
                Error(model, Ids.BadIdentifier, $"Control id '{id}' is not a valid C# identifier", idNode!);
                return;
            }

            var kind = Catalog.Find(type);
            string? userControl = null;
            if (kind == null && type != null && _userControls != null && _userControls.TryGetValue(type, out var ucFull))
            {
                if (ucFull == model.FullName)
                {
                    Error(model, Ids.BadParent, $"'{type}' cannot contain itself", typeNode!);
                    return;
                }
                kind = Catalog.UserControlKind;
                userControl = ucFull;
            }
            if (kind == null)
            {
                Error(model, Ids.UnknownTypeOrEvent,
                    $"Unknown control type '{type}' for '{id}'. Known: {string.Join(", ", Catalog.Kinds.Select(k => k.Name))}",
                    typeNode ?? c);
                return;
            }

            if (ids.TryGetValue(id, out var existing))
            {
                Error(model, Ids.DuplicateId, $"Control id '{id}' is used more than once (first as a {existing.Type}); try '{FreeId(id, ids)}'", idNode!);
                return;
            }

            string where = parent?.Name ?? "the form";
            if ((kind.Parents != null && (parent == null || Array.IndexOf(kind.Parents, parent.Name) < 0)) ||
                (parent?.Children != null && Array.IndexOf(parent.Children, kind.Name) < 0) ||
                (!kind.Visual && parent != null) || (parent != null && !parent.Visual && kind.Visual && parent.Children == null))
            {
                string allowed = kind.Parents != null ? string.Join(" or ", kind.Parents) : !kind.Visual ? "the form (top level)" : "another container";
                model.Diagnostics.Add(new SchemaDiagnostic(Ids.BadParent, Severity.Error, $"A {kind.Name} cannot be placed in {where}; put '{id}' in {allowed}", typeNode!.Start, typeNode.End));
            }

            var info = new ControlInfo { Id = id, Type = kind.Name, UserControl = userControl, Start = idNode!.Start, End = idNode.End };
            ids[id] = info;
            model.Controls.Add(info);

            CheckUnknown(model, c, Catalog.CommonProperties.Concat(kind.Properties), kind.Name);
            foreach (var key in new[] { "width", "height" })
                NumberField(model, c, key, 0, 20000);

            var anim = c["animations"];
            if (anim != null)
                ReadAnimations(model, anim);

            var events = c["events"];
            if (events != null)
                ReadEvents(model, events, id, kind.Events, kind);

            var dock = c["dock"];
            if (dock != null && (!dock.IsString || Array.IndexOf(Catalog.Docks, dock.Text) < 0))
                Error(model, Ids.InvalidSchema, $"\"dock\" must be one of: {string.Join(", ", Catalog.Docks)}", dock);
            CheckLook(model, c);

            var children = c["children"];
            if (children != null)
            {
                if (children.Kind != JsonKind.Array)
                    Error(model, Ids.InvalidSchema, "\"children\" must be an array", children);
                else if (!kind.IsContainer)
                    Error(model, Ids.BadParent, $"A {kind.Name} cannot contain controls", c.KeyNode("children")!);
                else
                    foreach (var child in children.Items!)
                        ReadControl(model, child, ids, kind);
            }
        }

        private static void ReadEvents(FormModel model, JsonNode events, string controlId, string[] allowed, ControlKind? kind)
        {
            if (events.Kind != JsonKind.Object)
            {
                Error(model, Ids.InvalidSchema, "\"events\" must be an object such as { \"Click\": \"OnSaveClick\" }", events);
                return;
            }

            foreach (var m in events.Members!)
            {
                string evt = m.Key.Text!;
                if (Array.IndexOf(allowed, evt) < 0)
                {
                    Error(model, Ids.UnknownTypeOrEvent,
                        $"'{(controlId.Length == 0 ? "Form" : controlId)}' has no event '{evt}'. Known: {string.Join(", ", allowed)}", m.Key);
                    continue;
                }

                string? handler = null;
                bool busy = false;
                JsonNode at = m.Value;
                if (m.Value.IsString)
                {
                    handler = m.Value.Text;
                }
                else if (m.Value.Kind == JsonKind.Object)
                {
                    var h = m.Value["handler"];
                    handler = h?.IsString == true ? h.Text : null;
                    busy = m.Value["busy"]?.Bool ?? false;
                    if (h != null) at = h;
                    CheckUnknown(model, m.Value, new[] { "handler", "busy" }, "event");
                }

                if (handler == null)
                {
                    Error(model, Ids.InvalidSchema, $"Event '{evt}' needs a handler name: \"{evt}\": \"OnSomething\" or {{ \"handler\": \"OnSomething\", \"busy\": true }}", m.Value);
                    continue;
                }
                if (!Identifier.IsValid(handler))
                {
                    Error(model, Ids.BadIdentifier, $"Handler '{handler}' is not a valid C# method name", at);
                    continue;
                }

                model.Events.Add(new EventBinding
                {
                    ControlId = controlId,
                    Event = evt,
                    Handler = handler,
                    Busy = busy,
                    ArgsType = kind?.ArgsFor(evt) ?? Catalog.FormArgsFor(evt),
                    Start = at.Start,
                    End = at.End,
                });
            }
        }

        private static void ReadAnimations(FormModel model, JsonNode anim)
        {
            if (anim.Kind != JsonKind.Array)
            {
                Error(model, Ids.InvalidSchema, "\"animations\" must be an array", anim);
                return;
            }
            foreach (var a in anim.Items!)
            {
                if (a.Kind != JsonKind.Object)
                {
                    Error(model, Ids.InvalidSchema, "An animation must be an object", a);
                    continue;
                }
                CheckUnknown(model, a, new[] { "on", "preset", "duration", "delay", "easing", "iterations", "keyframes" }, "animation");
                var on = a["on"];
                if (on == null || !on.IsString || Array.IndexOf(Catalog.AnimationTriggers, on.Text) < 0)
                    Error(model, Ids.InvalidSchema, $"Animation \"on\" must be one of: {string.Join(", ", Catalog.AnimationTriggers)}", on ?? a);
                var preset = a["preset"];
                if (preset != null && (!preset.IsString || Array.IndexOf(Catalog.AnimationPresets, preset.Text) < 0))
                    Error(model, Ids.InvalidSchema, $"Unknown animation preset. Known: {string.Join(", ", Catalog.AnimationPresets)}", preset);
                if (preset == null && a["keyframes"] == null)
                    Error(model, Ids.InvalidSchema, "Animation needs a \"preset\" or \"keyframes\"", a);
                NumberField(model, a, "duration", 0, 60000);
                NumberField(model, a, "delay", 0, 60000);
            }
        }

        /// <summary>Values of the appearance properties (where present).</summary>
        private static void CheckLook(FormModel model, JsonNode obj)
        {
            EnumField(model, obj, "backgroundImageLayout", Catalog.ImageLayouts);
            EnumField(model, obj, "borderStyle", Catalog.BorderStyles);
            EnumField(model, obj, "textAlign", Catalog.TextAligns);
            EnumField(model, obj, "imageAlign", Catalog.ImageAligns);
            if (obj["opacity"] != null) NumberField(model, obj, "opacity", 0, 1);
            var font = obj["font"];
            if (font == null) return;
            if (font.Kind != JsonKind.Object)
            {
                Error(model, Ids.InvalidSchema, "\"font\" must be an object, e.g. { \"family\": \"Segoe UI\", \"size\": 14, \"bold\": true }", font);
                return;
            }
            CheckUnknown(model, font, Catalog.FontKeys, "font");
            NumberField(model, font, "size", 1, 400);
        }

        private static void EnumField(FormModel model, JsonNode obj, string key, string[] values)
        {
            var n = obj[key];
            if (n != null && (!n.IsString || Array.IndexOf(values, n.Text) < 0))
                Error(model, Ids.InvalidSchema, $"\"{key}\" must be one of: {string.Join(", ", values)}", n);
        }

        private static void NumberField(FormModel model, JsonNode obj, string key, double min, double max)
        {
            var n = obj[key];
            if (n == null) return;
            var v = n.Number;
            if (v == null || v < min || v > max)
                Error(model, Ids.InvalidSchema, $"\"{key}\" must be a number between {min} and {max}", n);
        }

        private static void CheckUnknown(FormModel model, JsonNode obj, IEnumerable<string> allowed, string what)
        {
            var set = new HashSet<string>(allowed, StringComparer.Ordinal);
            foreach (var m in obj.Members!)
                if (!set.Contains(m.Key.Text!) && !m.Key.Text!.StartsWith("$", StringComparison.Ordinal))
                    model.Diagnostics.Add(new SchemaDiagnostic(Ids.UnknownProperty, Severity.Warning,
                        $"Unknown {what} property '{m.Key.Text}'" + Suggest(m.Key.Text!, set), m.Key.Start, m.Key.End));
        }

        private static string Suggest(string key, HashSet<string> set)
        {
            string? best = null;
            int bestD = 3;
            foreach (var s in set)
            {
                int d = Distance(key.ToLowerInvariant(), s.ToLowerInvariant());
                if (d < bestD) { bestD = d; best = s; }
            }
            return best == null ? "" : $"; did you mean '{best}'?";
        }

        private static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        private static string FreeId(string id, Dictionary<string, ControlInfo> ids)
        {
            string stem = id.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            for (int i = 2; ; i++)
                if (!ids.ContainsKey(stem + i)) return stem + i;
        }

        private static void Error(FormModel model, string id, string message, JsonNode at) =>
            model.Diagnostics.Add(new SchemaDiagnostic(id, Severity.Error, message, at.Start, at.End));
    }

    internal static class Identifier
    {
        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue",
            "decimal","default","delegate","do","double","else","enum","event","explicit","extern","false","finally",
            "fixed","float","for","foreach","goto","if","implicit","in","int","interface","internal","is","lock","long",
            "namespace","new","null","object","operator","out","override","params","private","protected","public",
            "readonly","ref","return","sbyte","sealed","short","sizeof","stackalloc","static","string","struct","switch",
            "this","throw","true","try","typeof","uint","ulong","unchecked","unsafe","ushort","using","virtual","void",
            "volatile","while",
        };

        public static bool IsValid(string? s)
        {
            if (string.IsNullOrEmpty(s) || Keywords.Contains(s!)) return false;
            if (!(char.IsLetter(s![0]) || s[0] == '_')) return false;
            foreach (char c in s)
                if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            return true;
        }
    }

    /// <summary>Default handler names, as WinForms' designer would pick them: btnLogin + Click -> OnLoginClick.</summary>
    internal static class HandlerNaming
    {
        private static readonly string[] Prefixes = { "btn", "txt", "lbl", "chk", "pnl", "cmb", "lst", "img", "tb", "cb" };

        public static string Suggest(string controlId, string evt, IEnumerable<string> taken)
        {
            var used = new HashSet<string>(taken, StringComparer.Ordinal);
            string stem = controlId.Length == 0 ? "Form" : Stem(controlId);
            string name = "On" + stem + evt;
            if (!used.Contains(name)) return name;

            // The short form is taken by another control: fall back to the full id.
            name = "On" + Pascal(controlId.Length == 0 ? "Form" : controlId) + evt;
            if (!used.Contains(name)) return name;
            for (int i = 2; ; i++)
                if (!used.Contains(name + i)) return name + i;
        }

        private static string Stem(string id)
        {
            foreach (var p in Prefixes)
                if (id.Length > p.Length && id.StartsWith(p, StringComparison.Ordinal) && char.IsUpper(id[p.Length]))
                    return id.Substring(p.Length);
            return Pascal(id);
        }

        private static string Pascal(string id) => id.Length == 0 ? id : char.ToUpperInvariant(id[0]) + id.Substring(1);
    }
}
