// Nelian.Forms page runtime: renders a *.pui.json schema and talks to the C# form.
// C# -> page: set, ack, focus, animate, error, schema, dialog, listen.
// Page -> C#: ready, evt, dialogResult, log.
(function () {
  'use strict';

  var cfg = window.__nf || {};
  var debug = !!cfg.debug;
  // Design mode (Cheren IDE's canvas): no events, no animations, hidden controls shown faded.
  var design = !!cfg.design;
  var root = document.getElementById('nf-root');
  var statesSheet = document.getElementById('nf-states');
  // Focus rings only after the Tab key (as in native apps): not when a page opens or after a click.
  (function () { var d = document.documentElement; addEventListener('keydown', function (e) { if (e.key === 'Tab') d.classList.add('nf-kbd'); }, true); addEventListener('mousedown', function () { d.classList.remove('nf-kbd'); }, true); })();
  var reduceMotion = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
  var EASE = 'cubic-bezier(0,0,0,1)';
  var CHECK = '<svg viewBox="0 0 12 12" aria-hidden="true"><path d="M2.6 6.3 5 8.6l4.4-5" fill="none" stroke="var(--nf-accent-fg)" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/></svg>';
  var CHEVRON = '<svg viewBox="0 0 12 12" aria-hidden="true"><path d="M3 4.5 6 7.5l3-3" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg>';
  var ARROW_RIGHT = '<svg viewBox="0 0 12 12" aria-hidden="true"><path d="M4.5 3 7.5 6l-3 3" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/></svg>';
  var TAB_H = 36, MENU_H = 30;

  var PRESETS = {
    fadeIn:     { k: [{ opacity: 0 }, { opacity: 1 }], d: 167 },
    fadeUp:     { k: [{ opacity: 0, transform: 'translateY(12px)' }, { opacity: 1, transform: 'none' }], d: 250 },
    fadeDown:   { k: [{ opacity: 0, transform: 'translateY(-12px)' }, { opacity: 1, transform: 'none' }], d: 250 },
    slideLeft:  { k: [{ opacity: 0, transform: 'translateX(24px)' }, { opacity: 1, transform: 'none' }], d: 250 },
    slideRight: { k: [{ opacity: 0, transform: 'translateX(-24px)' }, { opacity: 1, transform: 'none' }], d: 250 },
    scaleIn:    { k: [{ opacity: 0, transform: 'scale(.96)' }, { opacity: 1, transform: 'none' }], d: 200 },
    shake:      { k: [{ transform: 'none' }, { transform: 'translateX(-6px)' }, { transform: 'translateX(6px)' }, { transform: 'translateX(-4px)' }, { transform: 'translateX(4px)' }, { transform: 'none' }], d: 360, e: 'ease-in-out' },
    pulse:      { k: [{ opacity: 1 }, { opacity: .55 }, { opacity: 1 }], d: 600, e: 'ease-in-out' }
  };

  var VARIANTS = {
    Button: { accent: 'nf-accent', subtle: 'nf-subtle' },
    Label: { title: 'nf-title', subtitle: 'nf-subtitle', caption: 'nf-caption', error: 'nf-error' }
  };

  var UNITLESS = { opacity: 1, zIndex: 1, fontWeight: 1, lineHeight: 1, flex: 1, flexGrow: 1, flexShrink: 1, order: 1, zoom: 1 };

  var schema = {};
  var entries = new Map();      // id -> entry
  var busyByCid = new Map();    // cid -> entry
  var cidSeq = 0;
  var listening = new Set(cfg.listen || []);
  var strings = cfg.strings || {};          // "@key" -> text (Application.Strings)
  var chrome = cfg.chrome || 'system';       // system | custom | none
  var LAYOUT = { StackPanel: 1, FlowLayoutPanel: 1, TableLayoutPanel: 1, SettingsCard: 1, ToolStrip: 1, StatusStrip: 1 };
  var SPLITTER = 4;   // SplitContainer bar width (px)
  var FLUENT = '"Segoe Fluent Icons","Segoe MDL2 Assets"';

  /** "@key" -> translated text; "@@x" -> "@x". Other values unchanged. */
  function tr(v) {
    if (typeof v !== 'string' || v.charAt(0) !== '@') return v;
    if (v.charAt(1) === '@') return v.slice(1);
    var k = v.slice(1);
    return Object.prototype.hasOwnProperty.call(strings, k) ? strings[k] : k;
  }

  function trDeep(v) {
    if (typeof v === 'string') return tr(v);
    if (Array.isArray(v)) return v.map(trDeep);
    if (v && typeof v === 'object') { var o = {}; for (var k in v) o[k] = trDeep(v[k]); return o; }
    return v;
  }
  var NO_TR = { foreColor: 1, backColor: 1, backgroundImage: 1, backgroundImageLayout: 1, font: 1, borderStyle: 1, borderColor: 1, imageAlign: 1, flyout: 1, transition: 1, placement: 1, allowDrop: 1, userControl: 1, style: 1, states: 1, image: 1, src: 1, html: 1, icon: 1, className: 1, contextMenu: 1, group: 1, columns: 0, selected: 1, displayStyle: 1, view: 1, fixedPanel: 1, orientation: 1 };

  // ------------------------------------------------------------------ bridge

  function send(m) {
    if (design) return;
    try { window.external.sendMessage(JSON.stringify(m)); }
    catch (e) { console.error('Nelian.Forms: no host', e); }
  }

  function log(msg) { send({ t: 'log', msg: String(msg) }); }

  window.addEventListener('error', function (e) { log(e.message + ' (' + e.lineno + ':' + e.colno + ')'); });
  window.addEventListener('unhandledrejection', function (e) { log('Unhandled rejection: ' + (e.reason && e.reason.message || e.reason)); });

  function onHostMessage(raw) {
    var m;
    try { m = JSON.parse(raw); } catch (_) { return; }
    // Changes made in one C# handler come as one array: applied together, before the page paints.
    if (Array.isArray(m)) m.forEach(function (x) { try { hostMessage(x); } catch (err) { log(err && err.stack || err); } });
    else if (m) hostMessage(m);
  }

  function hostMessage(m) {
    var e = m.id != null ? entries.get(m.id) : null;
    switch (m.t) {
      case 'set': if (e) apply(e, m.p, m.v, false); break;
      case 'ack': ack(m.cid); break;
      case 'focus': if (e) focusEntry(e); break;
      case 'animate': if (e && e.node) play(e.node, m.a); break;
      case 'error': devNotice(m.msg); break;
      case 'schema': if (m.strings) strings = m.strings; render(m.schema, m.state); break;
      case 'dialog': Dialogs.push(m); break;
      case 'listen': if (m.on) listening.add(m.ev); else listening.delete(m.ev); break;
      case 'strings': strings = m.strings || {}; render(m.schema || schema, m.state); break;
      case 'toast': toast(m.text, m.severity, m.ms); break;
      case 'theme':
        document.documentElement.setAttribute('data-theme', m.theme || 'system');
        entries.forEach(function (x) {
          try { if (x.frame) x.frame.contentDocument.documentElement.style.colorScheme = getComputedStyle(document.documentElement).colorScheme; } catch (_) { }
        });
        break;
      case 'css': if (m.value == null) document.documentElement.style.removeProperty(m.name); else document.documentElement.style.setProperty(m.name, m.value); break;
      case 'winstate': winState(m.state); break;
      case 'html': if (e && e.html) e.html.receive(m); break;
      case 'ctxmenu': if (e) Menus.context(e, m.x, m.y, null); break;
      case 'add': if (m.strings) Object.assign(strings, m.strings); addControl(m.def, m.parent, m.index, m.state); break;
      case 'remove': if (e) removeControl(e); break;
      case 'zorder': if (e) zOrder(e, m.front); break;
      case 'rtb': if (e && e.rtb) rtbAppend(e, m); break;
      case 'errmark': if (e && e.node) errMark(e, m.text); break;
      case 'readfile': readDropped(m); break;
      case 'flyout': if (e) { if (m.show) { e.opener = m.at ? entries.get(m.at) : null; showFlyout(e, e.opener, m.placement); } else hideFlyout(e); } break;
      case 'formdrop': schema.allowDrop = !!m.on; break;
    }
  }

  // ------------------------------------------------------------------ helpers

  function el(tag, cls) {
    var n = document.createElement(tag);
    if (cls) n.className = cls;
    return n;
  }

  function cssName(k) { return k.indexOf('-') >= 0 ? k : k.replace(/[A-Z]/g, function (c) { return '-' + c.toLowerCase(); }); }

  function cssValue(k, v) { return typeof v === 'number' && !UNITLESS[k] ? v + 'px' : String(v); }

  function decl(rules) {
    var s = '';
    for (var k in rules) if (rules[k] != null) s += cssName(k) + ':' + cssValue(k, rules[k]) + ' !important;';
    return s;
  }

  function num(v, d) { var n = Number(v); return isFinite(n) ? n : d; }

  function clamp(v, lo, hi) { return Math.min(hi, Math.max(lo, v)); }

  function focusEntry(e) {
    var t = e.input || e.focusEl || e.node;
    if (t && t.focus) t.focus();
  }

  // ------------------------------------------------------------------ control types
  // Each type: build(e) creates e.node (+ e.input / e.textEl / e.content), set(e, prop, value) handles
  // its own properties, wire(e) hooks events, container: children go into e.content.

  var TYPES = {
    Panel: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-panel'); },
      set: function (e, p, v) { if (p === 'surface') { e.node.classList.toggle('nf-card', v !== 'none'); return true; } },
      defaults: { surface: 'card' },
      wire: function (e) { clickOnSelf(e); }
    },

    // A user control instance: its own controls (ids "card1.x") in a plain box; it draws nothing itself.
    UserControl: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-uc'); },
      set: function (e, p, v) { if (p === 'userControl') { e.node.dataset.uc = v || ''; return true; } },
      wire: function (e) { clickOnSelf(e); }
    },

    GroupBox: {
      container: true,
      build: function (e) {
        e.node = e.content = el('div', 'nf-group');
        e.textEl = el('span', 'nf-group-title');
        e.node.appendChild(e.textEl);
      },
      wire: function (e) { clickOnSelf(e); }
    },

    TabControl: {
      container: true,
      build: function (e) {
        e.node = el('div', 'nf-tabctl');
        e.bar = el('div', 'nf-tabbar');
        e.bar.setAttribute('role', 'tablist');
        e.content = el('div', 'nf-tabbody');
        e.node.appendChild(e.bar);
        e.node.appendChild(e.content);
        e.selected = num(e.def.selectedIndex, 0);
      },
      childSize: function (e, pw, ph) { return { w: pw - e.bx, h: ph - e.by - (e.def.headerVisible === false ? 0 : TAB_H) }; },
      set: function (e, p, v) { if (p === 'selectedIndex') { selectTab(e, num(v, 0), false); return true; } },
      afterChildren: function (e) { buildTabBar(e); selectTab(e, e.selected, false); }
    },

    TabPage: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-page'); e.node.setAttribute('role', 'tabpanel'); },
      ownPlacement: true,
      set: function (e, p, v) {
        if (p === 'text') { if (e.tab) e.tab.textContent = v == null ? '' : v; return true; }
        if (p === 'visible') { if (e.tab) e.tab.classList.toggle('nf-hidden', v === false); return true; }
      }
    },

    Label: {
      build: function (e) { e.node = e.textEl = el('div', 'nf-label'); },
      set: function (e, p, v) {
        // "markup": **bold** in the text (text only, never HTML)
        if (p === 'markup') { e.markup = !!v; labelText(e, e.def.text); return true; }
        if (p === 'text' && e.markup) { e.def.text = v; labelText(e, v); return true; }
      },
      wire: function (e) { e.node.addEventListener('click', function () { fire(e, 'Click', {}); }); dbl(e); }
    },

    LinkLabel: {
      build: function (e) {
        e.node = el('div', 'nf-label');
        // No href: a real link would show the browser's URL bubble on hover.
        e.textEl = el('span', 'nf-link');
        e.textEl.setAttribute('role', 'link');
        e.textEl.tabIndex = 0;
        e.node.appendChild(e.textEl);
        e.focusEl = e.textEl;
      },
      wire: function (e) {
        e.textEl.addEventListener('click', function () { fire(e, 'LinkClicked', {}); });
        e.textEl.addEventListener('keydown', function (ev) { if (ev.key === 'Enter' || ev.key === ' ') { ev.preventDefault(); ev.nfHandled = true; fire(e, 'LinkClicked', {}); } });
      }
    },

    Button: {
      build: function (e) {
        e.node = el('button', 'nf-btn');
        e.node.type = 'button';
        e.iconEl = el('span', 'nf-bicon');
        setIcon(e.iconEl, null);
        e.imgEl = el('img', 'nf-bimg nf-hidden');
        e.imgEl.alt = '';
        e.imgEl.draggable = false;
        e.textEl = el('span', 'nf-hidden');   // shown by the first text: an empty span would still take the gap
        e.badgeEl = el('span', 'nf-bbadge nf-hidden');
        e.node.appendChild(e.iconEl);
        e.node.appendChild(e.imgEl);
        e.node.appendChild(e.textEl);
        e.node.appendChild(e.badgeEl);
      },
      // "icon": a Segoe glyph ("\uE710") or an image URL / data: URI, before the text (WinForms Button.Image).
      set: function (e, p, v) {
        if (p === 'icon') { setIcon(e.iconEl, v); return true; }
        // "badge": a small muted text after the label (a tab's count).
        if (p === 'badge') { e.badgeEl.textContent = v || ''; e.badgeEl.classList.toggle('nf-hidden', !v); return true; }
        // "image": a picture at its own size beside the text; "imageAlign": which side (WinForms Image + TextImageRelation).
        if (p === 'image') { if (v) e.imgEl.src = v; else e.imgEl.removeAttribute('src'); e.imgEl.classList.toggle('nf-hidden', !v); return true; }
        if (p === 'imageAlign') { ['right', 'top', 'bottom'].forEach(function (k) { e.node.classList.toggle('nf-img-' + k, v === k); }); return true; }
        if (p === 'iconSize') { if (v > 0) e.iconEl.style.setProperty('--nf-bicon', v + 'px'); else e.iconEl.style.removeProperty('--nf-bicon'); return true; }
        if (p === 'text') { e.textEl.textContent = v == null ? '' : v; e.textEl.classList.toggle('nf-hidden', !v); return true; }
      },
      wire: function (e) { e.node.addEventListener('click', function () { fire(e, 'Click', {}); }); }
    },

    TextBox: {
      build: function (e) {
        var multi = !!e.def.multiline;
        e.node = e.input = el(multi ? 'textarea' : 'input', 'nf-input' + (multi ? ' nf-multi' : ''));
        if (!multi) e.input.type = 'text';
        e.input.spellcheck = false;
        e.input.autocomplete = 'off';
      },
      set: function (e, p, v) {
        var inp = e.input;
        switch (p) {
          case 'text': if (inp.value !== (v || '')) inp.value = v || ''; return true;
          case 'placeholder': inp.placeholder = v || ''; return true;
          case 'password': if (inp.tagName === 'INPUT') inp.type = v ? 'password' : 'text'; return true;
          case 'readOnly': inp.readOnly = !!v; return true;
          case 'maxLength': if (v > 0) inp.maxLength = v; else inp.removeAttribute('maxlength'); return true;
          case 'multiline': return true;   // fixed at build time
        }
      },
      wire: function (e) {
        var inp = e.input, multi = inp.tagName === 'TEXTAREA';
        inp.addEventListener('input', function () { fire(e, 'TextChanged', { text: inp.value }); });
        inp.addEventListener('keydown', function (ev) {
          if (ev.key !== 'Enter' || ev.isComposing) return;
          if (multi && !(ev.ctrlKey || ev.metaKey)) return;
          // With a Submit handler, Enter is the box's; without one it reaches the form's AcceptButton.
          if (e.def.events && e.def.events.Submit) { ev.preventDefault(); ev.nfHandled = true; }
          else if (multi) ev.preventDefault();
          fire(e, 'Submit', { text: inp.value });
        });
        inp.addEventListener('focus', function () { fire(e, 'Enter', { text: inp.value }); });
        inp.addEventListener('blur', function () { fire(e, 'Leave', { text: inp.value }); });
      }
    },

    CheckBox: {
      build: function (e) { buildCheck(e, 'checkbox'); },
      set: function (e, p, v) { if (p === 'checked') { e.input.checked = !!v; return true; } },
      wire: function (e) { e.input.addEventListener('change', function () { fire(e, 'CheckedChanged', { checked: e.input.checked }); }); }
    },

    RadioButton: {
      build: function (e) {
        buildCheck(e, 'radio');
        e.node.classList.add('nf-radio');
        e.input.name = radioGroup(e);
        e.wasChecked = !!e.def.checked;
      },
      set: function (e, p, v) {
        if (p === 'checked') {
          e.input.checked = !!v;
          e.wasChecked = !!v;
          return true;
        }
        if (p === 'group') { e.def.group = v; e.input.name = radioGroup(e); return true; }
      },
      wire: function (e) {
        e.input.addEventListener('change', function () {
          // The browser unchecks the others silently: report every change, unchecked first (WinForms order).
          var changed = [];
          entries.forEach(function (o) {
            if (o.def.type !== 'RadioButton' || o.input.name !== e.input.name) return;
            if (o.input.checked !== o.wasChecked) { o.wasChecked = o.input.checked; changed.push(o); }
          });
          changed.sort(function (a, b) { return a.input.checked - b.input.checked; });
          changed.forEach(function (o) { fire(o, 'CheckedChanged', { checked: o.input.checked }); });
        });
      }
    },

    ComboBox: {
      build: function (e) {
        e.node = el('div', 'nf-select');
        e.input = el('select');
        e.node.appendChild(e.input);
        var chev = el('span', 'nf-chev');
        chev.innerHTML = CHEVRON;
        e.node.appendChild(chev);
        e.items = [];
        e.sel = -1;
      },
      set: function (e, p, v) {
        if (p === 'items') { e.items = Array.isArray(v) ? v.map(String) : []; fillSelect(e); return true; }
        if (p === 'selectedIndex') { e.sel = num(v, -1); fillSelect(e); return true; }
        if (p === 'placeholder') { e.placeholder = v || ''; fillSelect(e); return true; }
      },
      wire: function (e) {
        e.input.addEventListener('mousedown', function (ev) {
          if (design || ev.button !== 0) return;
          ev.preventDefault();   // no browser popup
          e.input.focus();
          if (openCombo && openCombo.e === e) closeCombo(); else showCombo(e);
        });
        e.input.addEventListener('keydown', function (ev) { comboKey(e, ev); });
        e.input.addEventListener('change', function () {
          e.sel = e.input.value === '' ? -1 : Number(e.input.value);
          fire(e, 'SelectedIndexChanged', { index: e.sel });
        });
      }
    },

    ListBox: {
      build: function (e) {
        e.node = el('div', 'nf-list');
        e.node.tabIndex = 0;
        e.node.setAttribute('role', 'listbox');
        e.focusEl = e.node;
        e.items = [];
        e.selSet = [];
        e.anchorIdx = -1;
      },
      set: function (e, p, v) {
        if (p === 'items') { e.items = Array.isArray(v) ? v.map(String) : []; e.selSet = e.selSet.filter(function (i) { return i < e.items.length; }); fillList(e); return true; }
        if (p === 'selectedIndex') { var i = num(v, -1); e.selSet = i >= 0 ? [i] : []; fillList(e); return true; }
        if (p === 'selectedIndices') { e.selSet = (v || []).slice(); fillList(e); return true; }
        if (p === 'multiSelect') { e.node.setAttribute('aria-multiselectable', v ? 'true' : 'false'); return true; }
      },
      wire: function (e) {
        e.node.addEventListener('mousedown', function (ev) {
          var row = ev.target.closest('.nf-item');
          if (!row) return;
          listSelect(e, +row.dataset.i, ev.ctrlKey || ev.metaKey, ev.shiftKey);
        });
        e.node.addEventListener('dblclick', function (ev) {
          var row = ev.target.closest('.nf-item');
          if (row) fire(e, 'DoubleClick', { index: +row.dataset.i });
        });
        e.node.addEventListener('keydown', function (ev) {
          var cur = e.selSet.length ? e.selSet[e.selSet.length - 1] : -1, n = e.items.length, next = null;
          if (ev.key === 'ArrowDown') next = Math.min(n - 1, cur + 1);
          else if (ev.key === 'ArrowUp') next = Math.max(0, cur - 1);
          else if (ev.key === 'Home') next = 0;
          else if (ev.key === 'End') next = n - 1;
          else if (ev.key === 'Enter' && cur >= 0) { fire(e, 'DoubleClick', { index: cur }); ev.preventDefault(); ev.nfHandled = true; return; }
          if (next == null || next < 0) return;
          ev.preventDefault();
          listSelect(e, next, false, ev.shiftKey);
        });
      }
    },

    NumericUpDown: {
      build: function (e) {
        e.node = el('div', 'nf-num');
        e.input = el('input');
        e.input.type = 'text';
        e.input.inputMode = 'decimal';
        e.input.spellcheck = false;
        var up = el('button', 'nf-spin nf-up'), down = el('button', 'nf-spin nf-down');
        up.type = down.type = 'button';
        up.tabIndex = down.tabIndex = -1;
        up.innerHTML = down.innerHTML = CHEVRON;
        e.node.appendChild(e.input);
        e.node.appendChild(up);
        e.node.appendChild(down);
        e.up = up; e.down = down;
        e.value = num(e.def.value, 0);
      },
      defaults: { value: 0 },
      set: function (e, p, v) {
        if (p === 'value') { e.value = num(v, 0); showNum(e); return true; }
        if (p === 'minimum' || p === 'maximum' || p === 'increment' || p === 'decimals') { e.def[p] = v; showNum(e); return true; }
      },
      wire: function (e) {
        var commit = function (val) {
          var d = e.def, step = num(d.increment, 1), dec = num(d.decimals, 0);
          var nv = clamp(Number(val.toFixed(Math.max(dec, 6))), num(d.minimum, 0), num(d.maximum, 100));
          nv = Number(nv.toFixed(dec));
          if (nv === e.value) { showNum(e); return; }
          e.value = nv;
          showNum(e);
          fire(e, 'ValueChanged', { value: nv });
          return step;
        };
        var parse = function () { var s = e.input.value.replace(',', '.'); var n = Number(s); return isFinite(n) && s.trim() !== '' ? n : e.value; };
        e.input.addEventListener('change', function () { commit(parse()); });
        e.input.addEventListener('keydown', function (ev) {
          var step = num(e.def.increment, 1);
          if (ev.key === 'ArrowUp') { ev.preventDefault(); commit(parse() + step); }
          else if (ev.key === 'ArrowDown') { ev.preventDefault(); commit(parse() - step); }
          else if (ev.key === 'Enter') { commit(parse()); }
        });
        e.up.addEventListener('click', function () { commit(e.value + num(e.def.increment, 1)); e.input.focus(); });
        e.down.addEventListener('click', function () { commit(e.value - num(e.def.increment, 1)); e.input.focus(); });
      }
    },

    TrackBar: {
      build: function (e) {
        e.node = el('div', 'nf-track');
        e.input = el('input', 'nf-range');
        e.input.type = 'range';
        e.node.appendChild(e.input);
      },
      set: function (e, p, v) {
        var i = e.input;
        if (p === 'value') { i.value = num(v, 0); paintRange(e); return true; }
        if (p === 'minimum') { i.min = num(v, 0); paintRange(e); return true; }
        if (p === 'maximum') { i.max = num(v, 10); paintRange(e); return true; }
        if (p === 'step') { i.step = num(v, 1); return true; }
      },
      defaults: { minimum: 0, maximum: 10, step: 1, value: 0 },
      wire: function (e) {
        e.input.addEventListener('input', function () { paintRange(e); fire(e, 'ValueChanged', { value: Number(e.input.value) }); });
      }
    },

    DateTimePicker: {
      build: function (e) {
        e.node = e.input = el('input', 'nf-input nf-date');
        e.input.type = inputTypeFor(e.def.format);
      },
      set: function (e, p, v) {
        var i = e.input;
        if (p === 'format') { i.type = inputTypeFor(v); return true; }
        if (p === 'value') { i.value = v || ''; return true; }
        if (p === 'minDate') { if (v) i.min = v; else i.removeAttribute('min'); return true; }
        if (p === 'maxDate') { if (v) i.max = v; else i.removeAttribute('max'); return true; }
      },
      wire: function (e) { e.input.addEventListener('change', function () { fire(e, 'ValueChanged', { value: e.input.value }); }); }
    },

    ProgressBar: {
      build: function (e) {
        e.node = el('div', 'nf-progress');
        e.node.setAttribute('role', 'progressbar');
        e.bar = el('div', 'nf-bar');
        e.node.appendChild(e.bar);
      },
      set: function (e, p, v) {
        if (p === 'value' || p === 'minimum' || p === 'maximum') { e.def[p] = v; paintProgress(e); return true; }
        if (p === 'marquee') { e.node.classList.toggle('nf-marquee', !!v); return true; }
      },
      defaults: { value: 0 }
    },

    PictureBox: {
      build: function (e) {
        e.node = el('div', 'nf-picture');
        e.img = el('img');
        e.img.alt = '';
        e.img.draggable = false;
        e.node.appendChild(e.img);
      },
      set: function (e, p, v) {
        if (p === 'image') { if (v) e.img.src = v; else e.img.removeAttribute('src'); e.img.classList.toggle('nf-hidden', !v); return true; }
        if (p === 'sizeMode') { e.node.dataset.mode = v || 'zoom'; return true; }
        if (p === 'text') { e.img.alt = v || ''; return true; }
      },
      defaults: { sizeMode: 'zoom' },
      wire: function (e) { e.node.addEventListener('click', function () { fire(e, 'Click', {}); }); dbl(e); }
    },

    DataGrid: {
      build: function (e) {
        e.node = el('div', 'nf-grid');
        e.node.tabIndex = 0;
        e.focusEl = e.node;
        e.table = el('table');
        e.thead = el('thead');
        e.tbody = el('tbody');
        e.table.appendChild(e.thead);
        e.table.appendChild(e.tbody);
        e.node.appendChild(e.table);
        e.cols = [];
        e.rows = [];
        e.selSet = [];
      },
      set: function (e, p, v) {
        if (p === 'columns') { e.cols = (v || []).map(function (c) { return typeof c === 'string' ? { header: c } : c || {}; }); fillGrid(e); return true; }
        if (p === 'rows') { e.rows = Array.isArray(v) ? v : []; e.selSet = e.selSet.filter(function (i) { return i < e.rows.length; }); fillGrid(e); return true; }
        if (p === 'selected') { e.selSet = (v || []).slice(); paintGridSel(e); return true; }
        if (p === 'readOnly') { e.def.readOnly = v; e.node.classList.toggle('nf-editable', v === false); return true; }
      },
      wire: function (e) {
        e.tbody.addEventListener('mousedown', function (ev) {
          var tr = ev.target.closest('tr[data-i]');
          if (tr) gridSelect(e, +tr.dataset.i, ev.ctrlKey || ev.metaKey, ev.shiftKey);
        });
        e.tbody.addEventListener('dblclick', function (ev) {
          var td = ev.target.closest('td'), tr = ev.target.closest('tr[data-i]');
          if (!tr || !td) return;
          if (gridEditable(e, td.cellIndex)) gridEdit(e, +tr.dataset.i, td.cellIndex);
          fire(e, 'CellDoubleClick', { row: +tr.dataset.i, col: td.cellIndex });
        });
        e.tbody.addEventListener('click', function (ev) {
          // A check box cell toggles with one click.
          var td = ev.target.closest('td'), tr = ev.target.closest('tr[data-i]');
          if (!tr || !td || !gridEditable(e, td.cellIndex)) return;
          var r = +tr.dataset.i, v = (e.rows[r] || [])[td.cellIndex];
          if (typeof v === 'boolean') gridCommit(e, r, td.cellIndex, !v);
        });
        e.node.addEventListener('keydown', function (ev) {
          var cur = e.selSet.length ? e.selSet[e.selSet.length - 1] : -1, n = e.rows.length, next = null;
          if (ev.key === 'ArrowDown') next = Math.min(n - 1, cur + 1);
          else if (ev.key === 'ArrowUp') next = Math.max(0, cur - 1);
          else if (ev.key === 'Home') next = 0;
          else if (ev.key === 'End') next = n - 1;
          else if (ev.key === 'Enter' && cur >= 0) { ev.preventDefault(); ev.nfHandled = true; fire(e, 'CellDoubleClick', { row: cur, col: 0 }); return; }
          else if (ev.key === 'F2' && cur >= 0 && gridEditable(e, 0)) { ev.preventDefault(); gridEdit(e, cur, firstEditable(e)); return; }
          if (next == null || next < 0) return;
          ev.preventDefault();
          gridSelect(e, next, false, ev.shiftKey);
        });
      }
    },

    // ---- layout panels: children flow (flex / grid) instead of x/y
    StackPanel: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-stack'); },
      set: function (e, p, v) { return layoutSet(e, p, v); },
      defaults: { orientation: 'vertical', spacing: 8, align: 'stretch' },
      wire: function (e) { clickOnSelf(e); }
    },
    FlowLayoutPanel: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-flow'); },
      set: function (e, p, v) { return layoutSet(e, p, v); },
      defaults: { spacing: 8, align: 'start' },
      wire: function (e) { clickOnSelf(e); }
    },
    TableLayoutPanel: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-table'); },
      set: function (e, p, v) {
        if (p === 'columns') { e.node.style.gridTemplateColumns = v || '1fr'; return true; }
        if (p === 'rows') { e.node.style.gridTemplateRows = v || ''; return true; }
        return layoutSet(e, p, v);
      },
      defaults: { columns: '1fr', spacing: 8 },
      wire: function (e) { clickOnSelf(e); }
    },

    SettingsCard: {
      container: true,
      build: function (e) {
        e.node = el('div', 'nf-scard');
        e.iconEl = el('span', 'nf-sicon');
        var txt = el('div', 'nf-stext');
        e.textEl = el('div', 'nf-shead');
        e.descEl = el('div', 'nf-sdesc');
        txt.appendChild(e.textEl);
        txt.appendChild(e.descEl);
        e.content = el('div', 'nf-sslot');
        e.chev = el('span', 'nf-schev');
        e.chev.innerHTML = ARROW_RIGHT;
        setIcon(e.iconEl, null);   // no icon: no empty space
        e.node.appendChild(e.iconEl);
        e.node.appendChild(txt);
        e.node.appendChild(e.content);
        e.node.appendChild(e.chev);
      },
      set: function (e, p, v) {
        if (p === 'description') { e.descEl.textContent = v || ''; e.descEl.classList.toggle('nf-hidden', !v); return true; }
        if (p === 'icon') { setIcon(e.iconEl, v); return true; }
        if (p === 'clickable') { e.node.classList.toggle('nf-clickable', !!v); e.node.tabIndex = v ? 0 : -1; return true; }
      },
      defaults: { clickable: false, description: '' },
      wire: function (e) {
        e.node.addEventListener('click', function (ev) {
          if (!e.def.clickable || ev.target.closest('.nf-sslot')) return;
          fire(e, 'Click', {});
        });
        e.node.addEventListener('keydown', function (ev) { if (e.def.clickable && ev.key === 'Enter' && ev.target === e.node) { ev.preventDefault(); ev.nfHandled = true; fire(e, 'Click', {}); } });
      }
    },

    ToggleSwitch: {
      build: function (e) {
        e.node = el('label', 'nf-toggle');
        e.input = el('input');
        e.input.type = 'checkbox';
        e.input.setAttribute('role', 'switch');
        var track = el('span', 'nf-tgl');
        e.textEl = el('span', 'nf-text');
        e.node.appendChild(e.input);
        e.node.appendChild(track);
        e.node.appendChild(e.textEl);
      },
      set: function (e, p, v) {
        if (p === 'checked') { e.input.checked = !!v; toggleText(e); return true; }
        if (p === 'onText' || p === 'offText') { e.def[p] = v; toggleText(e); return true; }
        if (p === 'text') { e.def.text = v; toggleText(e); return true; }
      },
      wire: function (e) { e.input.addEventListener('change', function () { toggleText(e); fire(e, 'CheckedChanged', { checked: e.input.checked }); }); }
    },

    ProgressRing: {
      build: function (e) {
        e.node = el('div', 'nf-ring');
        e.node.setAttribute('role', 'progressbar');
        e.node.innerHTML = '<svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="6.5"/></svg>';
      },
      set: function (e, p, v) {
        if (p === 'active') { e.node.classList.toggle('nf-off', v === false); return true; }
        if (p === 'size') { var n = num(v, 24); e.node.style.width = e.node.style.height = n + 'px'; return true; }
      },
      defaults: { size: 24, active: true }
    },

    InfoBar: {
      build: function (e) {
        e.node = el('div', 'nf-infobar');
        e.node.setAttribute('role', 'status');
        e.iconEl = el('span', 'nf-iicon');
        var body = el('div', 'nf-ibody');
        e.titleEl = el('b', 'nf-ititle');
        e.textEl = el('span', 'nf-itext');
        body.appendChild(e.titleEl);
        body.appendChild(e.textEl);
        e.close = el('button', 'nf-iclose');
        e.close.type = 'button';
        e.close.setAttribute('aria-label', 'Close');
        e.close.innerHTML = '<svg viewBox="0 0 12 12"><path d="M3 3l6 6M9 3 3 9" stroke="currentColor" stroke-width="1.2" stroke-linecap="round"/></svg>';
        e.node.appendChild(e.iconEl);
        e.node.appendChild(body);
        e.node.appendChild(e.close);
      },
      set: function (e, p, v) {
        if (p === 'severity') { e.node.dataset.sev = v || 'info'; e.iconEl.innerHTML = SEV_ICON[v] || SEV_ICON.info; return true; }
        if (p === 'title') { e.titleEl.textContent = v || ''; e.titleEl.classList.toggle('nf-hidden', !v); return true; }
        if (p === 'closable') { e.close.classList.toggle('nf-hidden', v === false); return true; }
      },
      defaults: { severity: 'info', title: '', closable: true },
      wire: function (e) { e.close.addEventListener('click', function () { setVisible(e, false, false); fire(e, 'Closed', {}); }); }
    },

    HtmlView: {
      build: function (e) {
        e.node = el('div', 'nf-htmlview');
        e.frame = el('iframe');
        e.frame.setAttribute('allowtransparency', 'true');
        e.frame.dataset.nfId = e.def.id;
        e.node.appendChild(e.frame);
        e.html = htmlBridge(e);
      },
      set: function (e, p, v) {
        if (p === 'src') { e.def.src = v; e.html.load(); return true; }
        if (p === 'html') { e.def.html = v; e.html.load(); return true; }
      }
    },

    WindowButtons: {
      build: function (e) {
        e.node = el('div', 'nf-winbtns');
        var mk = function (cls, glyph, svg, label, act) {
          var b = el('button', 'nf-wb ' + cls);
          b.type = 'button';
          b.tabIndex = -1;
          b.setAttribute('aria-label', label);
          b.innerHTML = document.documentElement.dataset.os === 'win' ? '<span class="nf-glyph">' + glyph + '</span>' : svg;
          if (!design) b.addEventListener('click', function () { send({ t: 'win', a: act }); });
          e.node.appendChild(b);
          return b;
        };
        e.minBtn = mk('nf-wmin', '\uE921', '<svg viewBox="0 0 10 10"><path d="M1 5h8" stroke="currentColor"/></svg>', 'Minimize', 'min');
        e.maxBtn = mk('nf-wmax', '\uE922', '<svg viewBox="0 0 10 10"><rect x="1.5" y="1.5" width="7" height="7" fill="none" stroke="currentColor"/></svg>', 'Maximize', 'max');
        mk('nf-wclose', '\uE8BB', '<svg viewBox="0 0 10 10"><path d="M1.5 1.5l7 7M8.5 1.5l-7 7" stroke="currentColor"/></svg>', 'Close', 'close');
        winButtons.push(e);
      },
      set: function (e, p, v) {
        if (p === 'minimize') { e.minBtn.classList.toggle('nf-hidden', v === false); return true; }
        if (p === 'maximize') { e.maxBtn.classList.toggle('nf-hidden', v === false); return true; }
      }
    },

    NavigationView: {
      container: true,
      build: function (e) {
        e.node = el('nav', 'nf-nav');
        e.node.setAttribute('role', 'tablist');
        e.node.setAttribute('aria-orientation', 'vertical');
        e.top = el('div', 'nf-navtop');
        e.bottom = el('div', 'nf-navbottom');
        e.ind = el('div', 'nf-navind');
        e.node.appendChild(e.top);
        e.node.appendChild(e.bottom);
        e.node.appendChild(e.ind);
        e.content = e.node;
        e.selected = num(e.def.selectedIndex, 0);
      },
      set: function (e, p, v) {
        if (p === 'selectedIndex') { navSelect(e, num(v, 0), false); return true; }
        if (p === 'compact') { e.node.classList.toggle('nf-compact', !!v); requestAnimationFrame(function () { navSelect(e, e.selected, false); }); return true; }
      },
      afterChildren: function (e) { buildNav(e); navSelect(e, e.selected, false); }
    },
    NavigationItem: { virtual: true, set: function (e, p, v) { e.def[p] = v; navUpdate(e, p); return true; } },

    // ---- TreeView: nodes [{ text, icon, expanded, children }], selected = index path
    TreeView: {
      build: function (e) {
        e.node = el('div', 'nf-tree');
        e.node.tabIndex = 0;
        e.node.setAttribute('role', 'tree');
        e.focusEl = e.node;
        e.nodes = [];
        e.sel = null;
        e.flat = [];
      },
      defaults: { showLines: true, fullRowSelect: true },
      set: function (e, p, v) {
        if (p === 'nodes') { e.nodes = Array.isArray(v) ? v : []; fillTree(e); return true; }
        if (p === 'selected') { e.sel = Array.isArray(v) ? v.slice() : null; treeReveal(e); fillTree(e); return true; }
        if (p === 'showLines') { e.node.classList.toggle('nf-lines', v !== false); return true; }
        if (p === 'fullRowSelect') { e.node.classList.toggle('nf-fullrow', v !== false); return true; }
      },
      wire: function (e) {
        e.node.addEventListener('mousedown', function (ev) {
          var row = ev.target.closest('.nf-tnode');
          if (!row) return;
          var r = e.flat[+row.dataset.i];
          if (ev.target.closest('.nf-twisty')) { if (r.node.children && r.node.children.length) treeToggle(e, r); return; }
          treeSelect(e, r.path);
        });
        e.node.addEventListener('dblclick', function (ev) {
          var row = ev.target.closest('.nf-tnode');
          if (!row || ev.target.closest('.nf-twisty')) return;
          var r = e.flat[+row.dataset.i];
          fire(e, 'NodeDoubleClick', { path: r.path });
          if (r.node.children && r.node.children.length) treeToggle(e, r);
        });
        e.node.addEventListener('keydown', function (ev) {
          var i = treeIndex(e), r = e.flat[i], next = null;
          if (ev.key === 'ArrowDown') next = Math.min(e.flat.length - 1, i + 1);
          else if (ev.key === 'ArrowUp') next = Math.max(0, i - 1);
          else if (ev.key === 'Home') next = 0;
          else if (ev.key === 'End') next = e.flat.length - 1;
          else if (ev.key === 'ArrowRight' && r) {
            if (r.node.children && r.node.children.length) { if (!r.node.expanded) treeToggle(e, r); else next = i + 1; }
          } else if (ev.key === 'ArrowLeft' && r) {
            if (r.node.expanded && r.node.children && r.node.children.length) treeToggle(e, r);
            else if (r.path.length > 1) { var up = r.path.slice(0, -1); next = e.flat.findIndex(function (x) { return x.path.join() === up.join(); }); }
          } else if (ev.key === 'Enter' && r) { ev.preventDefault(); ev.nfHandled = true; fire(e, 'NodeDoubleClick', { path: r.path }); return; }
          else return;
          ev.preventDefault();
          if (next != null && next >= 0 && e.flat[next]) treeSelect(e, e.flat[next].path);
        });
      }
    },

    // ---- ListView: details table, list, large icons or tiles
    ListView: {
      build: function (e) {
        e.node = el('div', 'nf-lv');
        e.node.tabIndex = 0;
        e.node.setAttribute('role', 'listbox');
        e.focusEl = e.node;
        e.cols = [];
        e.items = [];
        e.selSet = [];
        e.anchorIdx = -1;
      },
      defaults: { view: 'details' },
      set: function (e, p, v) {
        if (p === 'view') { e.view = v || 'details'; e.node.dataset.view = e.view; fillLv(e); return true; }
        if (p === 'columns') { e.cols = (v || []).map(function (c) { return typeof c === 'string' ? { header: c } : c || {}; }); fillLv(e); return true; }
        if (p === 'items') { e.items = (Array.isArray(v) ? v : []).map(function (it) { return typeof it === 'string' ? { text: it } : Array.isArray(it) ? { text: it[0], subItems: it.slice(1) } : it || {}; }); e.selSet = e.selSet.filter(function (i) { return i < e.items.length; }); fillLv(e); return true; }
        if (p === 'selected') { e.selSet = (v || []).slice(); paintLv(e); return true; }
        if (p === 'gridLines') { e.node.classList.toggle('nf-gridlines', !!v); return true; }
        if (p === 'multiSelect') { e.node.setAttribute('aria-multiselectable', v ? 'true' : 'false'); return true; }
      },
      wire: function (e) {
        e.node.addEventListener('mousedown', function (ev) {
          var th = ev.target.closest('.nf-lvh');
          if (th) { fire(e, 'ColumnClick', { column: +th.dataset.c }); return; }
          var it = ev.target.closest('.nf-lvi');
          if (it) lvSelect(e, +it.dataset.i, ev.ctrlKey || ev.metaKey, ev.shiftKey);
        });
        e.node.addEventListener('dblclick', function (ev) {
          if (ev.target.closest('.nf-lvi')) fire(e, 'ItemActivate', { selected: e.selSet.slice() });
        });
        e.node.addEventListener('keydown', function (ev) {
          var cur = e.selSet.length ? e.selSet[e.selSet.length - 1] : -1, n = e.items.length, next = null;
          var step = 1;
          if (e.view === 'largeIcon' || e.view === 'tile') {
            var first = e.node.querySelector('.nf-lvi');
            if (first) step = Math.max(1, Math.floor(e.body.clientWidth / first.offsetWidth));
          }
          if (ev.key === 'ArrowDown') next = Math.min(n - 1, cur + step);
          else if (ev.key === 'ArrowUp') next = Math.max(0, cur - step);
          else if (ev.key === 'ArrowRight' && step > 1) next = Math.min(n - 1, cur + 1);
          else if (ev.key === 'ArrowLeft' && step > 1) next = Math.max(0, cur - 1);
          else if (ev.key === 'Home') next = 0;
          else if (ev.key === 'End') next = n - 1;
          else if (ev.key === 'Enter' && cur >= 0) { ev.preventDefault(); ev.nfHandled = true; fire(e, 'ItemActivate', { selected: e.selSet.slice() }); return; }
          else if (ev.key === 'a' && (ev.ctrlKey || ev.metaKey) && e.def.multiSelect) { ev.preventDefault(); e.selSet = e.items.map(function (_, i) { return i; }); paintLv(e); fire(e, 'SelectedIndexChanged', { selected: e.selSet.slice() }); return; }
          if (next == null || next < 0) return;
          ev.preventDefault();
          lvSelect(e, next, false, ev.shiftKey);
        });
      }
    },

    // ---- SplitContainer: two SplitterPanels and a draggable bar
    SplitContainer: {
      container: true,
      build: function (e) {
        e.node = e.content = el('div', 'nf-split');
        e.bar = el('div', 'nf-splitter');
        e.node.appendChild(e.bar);
      },
      defaults: { orientation: 'vertical', splitterDistance: 200, fixedPanel: 'none', panel1MinSize: 25, panel2MinSize: 25 },
      set: function (e, p, v, initial) {
        if (['orientation', 'splitterDistance', 'fixedPanel', 'panel1MinSize', 'panel2MinSize', 'isSplitterFixed', 'panel1Collapsed', 'panel2Collapsed'].indexOf(p) < 0) return false;
        e.def[p] = v;
        if (p === 'splitterDistance' && !initial) e.ratio = null;
        if (e.panels) splitLayout(e);
        return true;
      },
      afterChildren: function (e) { e.panels = e.kids.filter(function (k) { return k.def.type === 'SplitterPanel'; }); splitLayout(e); },
      wire: function (e) { splitDrag(e); }
    },
    SplitterPanel: {
      container: true,
      ownPlacement: true,
      build: function (e) {
        e.node = e.content = el('div', 'nf-spanel');
        var sc = e.parentEntry, i = sc ? sc.kids.length - 1 : 0;
        if (sc && sc.def.type === 'SplitContainer') {
          // Its design size (for its children's anchors): what the splitter leaves at the design size.
          var vert = sc.def.orientation !== 'horizontal', total = vert ? e.pw : e.ph, d = splitDist(sc, total);
          var mine = sc.def.panel1Collapsed ? (i ? total : 0) : sc.def.panel2Collapsed ? (i ? 0 : total) : i ? total - d - SPLITTER : d;
          if (vert) { e.dw = mine; e.dh = e.ph; } else { e.dw = e.pw; e.dh = mine; }
        }
      },
      wire: function (e) { clickOnSelf(e); }
    },

    // ---- tool and status bars (children flow in a row)
    ToolStrip: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-toolstrip'); e.node.setAttribute('role', 'toolbar'); },
      dockDefault: 'top',
      heightDefault: 36
    },
    StatusStrip: {
      container: true,
      build: function (e) { e.node = e.content = el('div', 'nf-statusstrip'); e.node.setAttribute('role', 'status'); },
      dockDefault: 'bottom',
      heightDefault: 26
    },
    ToolStripButton: {
      build: function (e) {
        e.node = el('button', 'nf-tsb');
        e.node.type = 'button';
        e.node.tabIndex = -1;   // tool bar items are not tab stops (WinForms)
        e.iconEl = el('span', 'nf-tsi');
        e.textEl = el('span', 'nf-tst');
        e.node.appendChild(e.iconEl);
        e.node.appendChild(e.textEl);
      },
      defaults: { displayStyle: 'iconAndText' },
      set: function (e, p, v) {
        if (p === 'icon') { setIcon(e.iconEl, v); e.node.classList.toggle('nf-noicon', !v); return true; }
        if (p === 'displayStyle') { e.node.dataset.ds = v || 'iconAndText'; return true; }
        if (p === 'checked') { e.def.checked = !!v; e.node.classList.toggle('nf-on', !!v); e.node.setAttribute('aria-pressed', v ? 'true' : 'false'); return true; }
        if (p === 'text') { e.textEl.textContent = v == null ? '' : v; e.node.setAttribute('aria-label', v || ''); return true; }
      },
      wire: function (e) {
        e.node.addEventListener('click', function () {
          if (e.def.checkOnClick) {
            apply(e, 'checked', !e.def.checked);
            fire(e, 'CheckedChanged', { checked: !!e.def.checked });
          }
          fire(e, 'Click', {});
        });
      }
    },
    ToolStripSeparator: {
      build: function (e) { e.node = el('div', 'nf-tssep'); e.node.setAttribute('role', 'separator'); }
    },
    StatusLabel: {
      build: function (e) {
        e.node = el('div', 'nf-slabel');
        e.iconEl = el('span', 'nf-tsi');
        e.textEl = el('span', 'nf-tst');
        e.node.appendChild(e.iconEl);
        e.node.appendChild(e.textEl);
      },
      set: function (e, p, v) {
        if (p === 'icon') { setIcon(e.iconEl, v); return true; }
        if (p === 'spring') { e.node.classList.toggle('nf-spring', !!v); return true; }
      },
      wire: function (e) { e.node.addEventListener('click', function () { fire(e, 'Click', {}); }); }
    },

    CheckedListBox: {
      build: function (e) {
        e.node = el('div', 'nf-list nf-clist');
        e.node.tabIndex = 0;
        e.node.setAttribute('role', 'listbox');
        e.focusEl = e.node;
        e.items = [];
        e.checked = [];
        e.sel = -1;
      },
      set: function (e, p, v) {
        if (p === 'items') { e.items = Array.isArray(v) ? v.map(String) : []; fillCheckList(e); return true; }
        if (p === 'checkedIndices') { e.checked = (v || []).slice(); fillCheckList(e); return true; }
        if (p === 'selectedIndex') { e.sel = num(v, -1); fillCheckList(e); return true; }
      },
      wire: function (e) {
        function toggle(i) {
          var at = e.checked.indexOf(i);
          if (at >= 0) e.checked.splice(at, 1); else e.checked.push(i);
          e.checked.sort(function (a, b) { return a - b; });
          fillCheckList(e);
          fire(e, 'ItemCheck', { index: i, checked: at < 0, checkedIndices: e.checked.slice() });
        }
        e.node.addEventListener('mousedown', function (ev) {
          var row = ev.target.closest('.nf-item');
          if (!row) return;
          var i = +row.dataset.i;
          if (e.sel !== i) { e.sel = i; fire(e, 'SelectedIndexChanged', { index: i }); }
          toggle(i);   // WinForms CheckOnClick
        });
        e.node.addEventListener('dblclick', function (ev) { var row = ev.target.closest('.nf-item'); if (row) fire(e, 'DoubleClick', { index: +row.dataset.i }); });
        e.node.addEventListener('keydown', function (ev) {
          var n = e.items.length, next = null;
          if (ev.key === 'ArrowDown') next = Math.min(n - 1, e.sel + 1);
          else if (ev.key === 'ArrowUp') next = Math.max(0, e.sel - 1);
          else if (ev.key === ' ' && e.sel >= 0) { ev.preventDefault(); toggle(e.sel); return; }
          if (next == null || next < 0) return;
          ev.preventDefault();
          e.sel = next;
          fillCheckList(e);
          fire(e, 'SelectedIndexChanged', { index: next });
        });
      }
    },

    MaskedTextBox: {
      build: function (e) {
        e.node = e.input = el('input', 'nf-input nf-masked');
        e.input.type = 'text';
        e.input.spellcheck = false;
        e.input.autocomplete = 'off';
      },
      defaults: { promptChar: '_' },
      set: function (e, p, v) {
        var inp = e.input;
        switch (p) {
          case 'text': if (inp.value !== (v || '')) inp.value = v || ''; return true;
          case 'mask': e.def.mask = v || ''; inp.placeholder = e.def.placeholder || maskPlaceholder(e.def.mask, e.def.promptChar); inp.maxLength = maskParse(e.def.mask).length || 524288; return true;
          case 'promptChar': e.def.promptChar = v; if (!e.def.placeholder) inp.placeholder = maskPlaceholder(e.def.mask, v); return true;
          case 'placeholder': e.def.placeholder = v; inp.placeholder = v || maskPlaceholder(e.def.mask, e.def.promptChar); return true;
          case 'readOnly': inp.readOnly = !!v; return true;
        }
      },
      wire: function (e) {
        var inp = e.input;
        inp.addEventListener('input', function () {
          if (!e.def.mask) { fire(e, 'TextChanged', { text: inp.value }); return; }
          var r = maskFormat(e.def.mask, maskRaw(e.def.mask, inp.value));
          if (inp.value !== r.text) { inp.value = r.text; inp.setSelectionRange(r.text.length, r.text.length); }
          if (r.rejected) fire(e, 'MaskInputRejected', { text: r.text });
          fire(e, 'TextChanged', { text: r.text });
        });
        inp.addEventListener('focus', function () { fire(e, 'Enter', { text: inp.value }); });
        inp.addEventListener('blur', function () { fire(e, 'Leave', { text: inp.value }); });
      }
    },

    MonthCalendar: {
      build: function (e) {
        e.node = el('div', 'nf-cal');
        e.node.tabIndex = 0;
        e.focusEl = e.node;
        var head = el('div', 'nf-calhead');
        e.prev = el('button', 'nf-calnav'); e.prev.type = 'button'; e.prev.tabIndex = -1; e.prev.setAttribute('aria-label', '<');
        e.next = el('button', 'nf-calnav'); e.next.type = 'button'; e.next.tabIndex = -1; e.next.setAttribute('aria-label', '>');
        e.prev.innerHTML = '<span class="nf-glyph">\uE76B</span>';
        e.next.innerHTML = '<span class="nf-glyph">\uE76C</span>';
        e.title = el('span', 'nf-caltitle');
        head.appendChild(e.title); head.appendChild(e.prev); head.appendChild(e.next);
        e.grid = el('div', 'nf-calgrid');
        e.grid.setAttribute('role', 'grid');
        e.node.appendChild(head);
        e.node.appendChild(e.grid);
        e.value = isoDate(new Date());
        e.view = new Date();
        e.view.setDate(1);
        calDays(e);
      },
      set: function (e, p, v) {
        if (p === 'value') { if (v) { e.value = v; var q = v.split('-'); e.view = new Date(+q[0], +q[1] - 1, 1); } calDays(e); return true; }
        if (p === 'minDate' || p === 'maxDate' || p === 'boldedDates') { e.def[p] = v; calDays(e); return true; }
      },
      wire: function (e) {
        e.prev.addEventListener('click', function () { e.view = new Date(e.view.getFullYear(), e.view.getMonth() - 1, 1); calDays(e); });
        e.next.addEventListener('click', function () { e.view = new Date(e.view.getFullYear(), e.view.getMonth() + 1, 1); calDays(e); });
        e.grid.addEventListener('click', function (ev) { var b = ev.target.closest('.nf-cald'); if (b && !b.disabled) calPick(e, b.dataset.d); });
        e.node.addEventListener('keydown', function (ev) {
          var step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 }[ev.key];
          if (ev.key === 'PageUp' || ev.key === 'PageDown') { ev.preventDefault(); e.view = new Date(e.view.getFullYear(), e.view.getMonth() + (ev.key === 'PageUp' ? -1 : 1), 1); calDays(e); return; }
          if (!step) return;
          ev.preventDefault();
          var p = e.value.split('-'), d = new Date(+p[0], +p[1] - 1, +p[2] + step);
          calPick(e, isoDate(d));
        });
      }
    },

    RichTextBox: {
      build: function (e) {
        e.node = el('div', 'nf-rtb');
        e.rtb = el('div', 'nf-rtbbody');
        e.rtb.spellcheck = false;
        e.node.appendChild(e.rtb);
        e.focusEl = e.rtb;
        e.rtb.tabIndex = 0;
      },
      defaults: { readOnly: false, wordWrap: true },
      set: function (e, p, v) {
        if (p === 'runs' || p === 'text') {
          var runs = p === 'runs' ? (v || []) : [{ t: v || '' }];
          e.rtb.textContent = '';
          runs.forEach(function (r) { e.rtb.appendChild(rtbRun(r)); });
          return true;
        }
        if (p === 'readOnly') { e.rtb.contentEditable = v ? 'false' : 'plaintext-only'; e.node.classList.toggle('nf-ro', !!v); return true; }
        if (p === 'wordWrap') { e.node.classList.toggle('nf-nowrap', v === false); return true; }
      },
      wire: function (e) { e.rtb.addEventListener('input', function () { fire(e, 'TextChanged', { text: e.rtb.innerText }); }); }
    },

    ErrorProvider: { virtual: true },
    NotifyIcon: { virtual: true },

    // ---- Expander: a header that shows / hides its content (WinUI Expander)
    Expander: {
      container: true,
      build: function (e) {
        e.node = el('div', 'nf-exp');
        var head = el('button', 'nf-exphead');
        head.type = 'button';
        e.iconEl = el('span', 'nf-sicon');
        var txt = el('span', 'nf-stext');
        e.textEl = el('span', 'nf-shead');
        e.descEl = el('span', 'nf-sdesc');
        txt.appendChild(e.textEl); txt.appendChild(e.descEl);
        e.chev = el('span', 'nf-expchev');
        head.appendChild(e.iconEl); head.appendChild(txt); head.appendChild(e.chev);
        e.head = head;
        e.focusEl = head;
        setIcon(e.iconEl, null);
        e.descEl.classList.add('nf-hidden');
        e.content = el('div', 'nf-expbody');
        e.node.appendChild(head);
        e.node.appendChild(e.content);
      },
      defaults: { expanded: true, description: '' },
      childSize: function (e, w, h) { return { w: w - e.bx, h: Math.max(0, h - EXP_HEAD - e.by) }; },
      set: function (e, p, v) {
        if (p === 'description') { e.descEl.textContent = v || ''; e.descEl.classList.toggle('nf-hidden', !v); return true; }
        if (p === 'icon') { setIcon(e.iconEl, v); return true; }
        if (p === 'expanded') { e.def.expanded = v !== false; expApply(e); return true; }
      },
      afterPlace: function (e) { if (e.def.expanded === false) e.node.style.height = EXP_HEAD + 'px'; },
      wire: function (e) {
        e.head.addEventListener('click', function () {
          e.def.expanded = e.def.expanded === false;
          expApply(e);
          fire(e, e.def.expanded ? 'Expanded' : 'Collapsed', { expanded: e.def.expanded });
        });
      }
    },

    // ---- Flyout: a light-dismiss popup with its own controls, opened at a control (WinUI Flyout)
    Flyout: {
      container: true,
      ownPlacement: function () { return !design; },
      build: function (e) {
        e.node = e.content = el('div', 'nf-flyout');
        e.node.setAttribute('role', 'dialog');
        if (!design) e.node.classList.add('nf-off');
      },
      defaults: { placement: 'bottom' }
    },

    ContextMenu: { virtual: true, container: true },

    MenuStrip: {
      container: true,
      build: function (e) { e.node = el('div', 'nf-menubar'); e.node.setAttribute('role', 'menubar'); e.content = e.node; },
      dockDefault: 'top',
      heightDefault: MENU_H,
      afterChildren: function (e) { Menus.buildBar(e); }
    },

    // Menu items are drawn by the menu bar (top level) and the popups (nested): no node of their own.
    MenuItem: { virtual: true, container: true, set: function (e, p, v) { e.def[p] = v; Menus.update(e, p); return true; } },
    MenuSeparator: { virtual: true },

    // Components: nothing on screen.
    Timer: { virtual: true }
  };

  function clickOnSelf(e) {
    e.node.addEventListener('click', function (ev) {
      if (ev.target === e.node || ev.target === e.textEl) fire(e, 'Click', {});
    });
    e.node.addEventListener('dblclick', function (ev) {
      if (ev.target === e.node) fire(e, 'DoubleClick', {});
    });
  }

  function dbl(e) { e.node.addEventListener('dblclick', function () { fire(e, 'DoubleClick', {}); }); }

  var SEV_ICON = {
    info: '<svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="7" fill="var(--nf-info)"/><path d="M8 7v4.5M8 4.6v.2" stroke="var(--nf-bg)" stroke-width="1.6" stroke-linecap="round"/></svg>',
    success: '<svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="7" fill="var(--nf-success)"/><path d="M5 8.2 7.1 10 11 6" fill="none" stroke="var(--nf-bg)" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/></svg>',
    warning: '<svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="7" fill="var(--nf-warn)"/><path d="M8 4.5V9M8 11.2v.2" stroke="var(--nf-bg)" stroke-width="1.6" stroke-linecap="round"/></svg>',
    error: '<svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="7" fill="var(--nf-error)"/><path d="M5.8 5.8l4.4 4.4M10.2 5.8l-4.4 4.4" stroke="var(--nf-bg)" stroke-width="1.6" stroke-linecap="round"/></svg>'
  };

  function layoutSet(e, p, v) {
    var st = e.node.style;
    switch (p) {
      case 'orientation': e.node.classList.toggle('nf-horizontal', v === 'horizontal'); return true;
      case 'spacing': st.gap = num(v, 8) + 'px'; return true;
      case 'align':
        st.alignItems = { start: 'flex-start', center: 'center', end: 'flex-end', stretch: 'stretch' }[v] || 'stretch';
        if (e.def.type === 'FlowLayoutPanel') st.justifyContent = { start: 'flex-start', center: 'center', end: 'flex-end', stretch: 'space-between' }[v] || 'flex-start';
        return true;
      case 'padding': st.padding = typeof v === 'number' ? v + 'px' : (v || ''); return true;
      case 'autoScroll': e.node.classList.toggle('nf-scroll', !!v); return true;
      case 'surface': e.node.classList.toggle('nf-card', v === 'card'); return true;
    }
  }

  /** A glyph character (icon fonts, emoji) or an image path. */
  function setIcon(host, v) {
    host.textContent = '';
    host.classList.toggle('nf-hidden', !v);
    if (!v) return;
    if (/[\/.]/.test(v) && v.length > 2) { var img = el('img'); img.src = v; img.alt = ''; img.draggable = false; host.appendChild(img); }
    else { var g = el('span', 'nf-glyph'); g.textContent = v; host.appendChild(g); }
  }

  function toggleText(e) {
    var on = e.input.checked;
    var t = on ? (e.def.onText != null ? e.def.onText : e.def.text) : (e.def.offText != null ? e.def.offText : e.def.text);
    e.textEl.textContent = tr(t) || '';
  }

  // ---- HtmlView: a same-origin iframe with a `nelian` object (post / onMessage)
  window.__nfHtmlBridge = function (id) { var e = entries.get(id); return e && e.html ? e.html.api() : null; };

  function htmlBridge(e) {
    var handlers = [], pending = [], api = null;
    function makeApi() {
      return api || (api = {
        post: function (v) { fire(e, 'Message', { data: v === undefined ? null : v }); },
        onMessage: function (fn) { handlers.push(fn); var q = pending; pending = []; q.forEach(function (m) { fn(m); }); }
      });
    }
    function load() {
      handlers = [];
      var d = e.def, f = e.frame;
      if (d.src) { f.removeAttribute('srcdoc'); f.src = d.src; }
      else {
        f.removeAttribute('src');
        // The bridge exists before the page's own scripts run.
        var scheme = getComputedStyle(document.documentElement).colorScheme || 'normal';
        f.srcdoc = '<!DOCTYPE html><html style="color-scheme:' + scheme + '"><head><meta charset="utf-8"><base href="' + document.baseURI + '"><script>window.nelian=parent.__nfHtmlBridge(' + JSON.stringify(d.id) + ')<\/script><style>html,body{margin:0;background:transparent}</style></head><body>' + (d.html || '') + '</body></html>';
      }
    }
    e.frame.addEventListener('load', function () {
      try {
        var w = e.frame.contentWindow;
        if (w && !w.nelian) { w.nelian = makeApi(); w.dispatchEvent(new Event('nelian-ready')); }
        if (w) {
          w.document.documentElement.style.colorScheme = getComputedStyle(document.documentElement).colorScheme;
          // Keys pressed inside the page still reach the form (KeyDown, menu shortcuts, Accept/Cancel).
          w.addEventListener('keydown', function (ev) { formKey(ev); }, true);
        }
      } catch (_) { /* another origin: no bridge */ }
      fire(e, 'Loaded', {});
    });
    return {
      load: load,
      api: makeApi,
      receive: function (m) {
        if (m.reload) { load(); return; }
        if (handlers.length) handlers.forEach(function (fn) { try { fn(m.data); } catch (err) { log(err); } });
        else pending.push(m.data);
      }
    };
  }

  // ---- window buttons and drag regions (titleBar: "custom")
  var winButtons = [];

  function winState(state) {
    document.body.classList.toggle('nf-max', state === 'maximized');
    winButtons.forEach(function (w) {
      var g = w.maxBtn.querySelector('.nf-glyph');
      if (g) g.textContent = state === 'maximized' ? '\uE923' : '\uE922';
      w.maxBtn.setAttribute('aria-label', state === 'maximized' ? 'Restore' : 'Maximize');
    });
  }

  var INTERACTIVE = 'button,input,select,textarea,a,[role=link],[role=switch],.nf-list,.nf-grid,.nf-nav button,iframe,label';

  function wireDrag() {
    if (design || chrome === 'system') return;
    document.addEventListener('mousedown', function (ev) {
      if (ev.button !== 0) return;
      var t = ev.target;
      if (t.closest(INTERACTIVE)) return;
      var c = t.closest('.nf-c');
      for (var x = c; x; x = x.parentElement && x.parentElement.closest('.nf-c')) {
        var en = entries.get(x.id);
        if (en && en.def.dragRegion) {
          ev.preventDefault();
          if (ev.detail === 2) send({ t: 'win', a: 'max' });
          else send({ t: 'win', a: 'drag', ht: 2 });
          return;
        }
      }
    });
    if (chrome !== 'custom') return;
    var os = document.documentElement.dataset.os;
    if (os === 'mac') return;   // macOS keeps its native edges and traffic lights
    if (os === 'linux') {
      // Chromeless on Linux: the page draws every resize edge (Win32 hit-test codes; the host maps them to GTK).
      var edges = el('div', 'nf-rzx');
      [['nf-rzw', 10], ['nf-rze', 11], ['nf-rzs', 15], ['nf-rzsw', 16], ['nf-rzse', 17]].forEach(function (p) {
        var d = el('i', p[0]);
        d.addEventListener('mousedown', function (ev) { if (ev.button === 0) { ev.preventDefault(); send({ t: 'win', a: 'drag', ht: p[1] }); } });
        edges.appendChild(d);
      });
      document.body.appendChild(edges);
    }
    // The top edge is inside the page once the caption is gone: resize from a thin strip.
    var rz = el('div', 'nf-rz');
    [['nf-rzl', 13], ['nf-rzm', 12], ['nf-rzr', 14]].forEach(function (p) {
      var d = el('i', p[0]);
      d.addEventListener('mousedown', function (ev) { if (ev.button === 0) { ev.preventDefault(); send({ t: 'win', a: 'drag', ht: p[1] }); } });
      rz.appendChild(d);
    });
    document.body.appendChild(rz);
  }

  // ---- NavigationView
  function buildNav(e) {
    e.top.textContent = '';
    e.bottom.textContent = '';
    e.items = e.kids.filter(function (k) { return k.def.type === 'NavigationItem'; });
    e.items.forEach(function (k, i) {
      var b = el('button', 'nf-navitem');
      b.type = 'button';
      b.setAttribute('role', 'tab');
      b.dataset.i = i;
      k.btn = b;
      k.iconEl = el('span', 'nf-navicon');
      k.labelEl = el('span', 'nf-navlabel');
      k.badgeEl = el('span', 'nf-navbadge');
      b.appendChild(k.iconEl);
      b.appendChild(k.labelEl);
      b.appendChild(k.badgeEl);
      ['text', 'icon', 'badge', 'enabled', 'visible', 'tooltip'].forEach(function (p) { navUpdate(k, p); });
      if (!design) b.addEventListener('click', function () { navSelect(e, i, true); fire(k, 'Click', {}); });
      (k.def.footer ? e.bottom : e.top).appendChild(b);
    });
  }

  function navUpdate(k, p) {
    if (!k.btn) return;
    var d = k.def;
    if (p === 'text') k.labelEl.textContent = tr(d.text) || '';
    if (p === 'icon') setIcon(k.iconEl, d.icon);
    if (p === 'badge') { k.badgeEl.textContent = d.badge || ''; k.badgeEl.classList.toggle('nf-hidden', !d.badge); }
    if (p === 'enabled') k.btn.disabled = d.enabled === false && !design;
    if (p === 'visible') k.btn.classList.toggle('nf-hidden', d.visible === false && !design);
    if (p === 'tooltip') { if (d.tooltip) k.btn.title = tr(d.tooltip); else k.btn.removeAttribute('title'); }
  }

  function navSelect(e, i, user) {
    if (!e.items) { e.selected = i; return; }
    var changed = i !== e.selected;
    e.selected = i;
    e.items.forEach(function (k, n) {
      k.btn.classList.toggle('nf-on', n === i);
      k.btn.setAttribute('aria-selected', n === i ? 'true' : 'false');
    });
    var cur = e.items[i];
    if (cur && cur.btn.offsetParent) {
      var nb = e.node.getBoundingClientRect(), bb = cur.btn.getBoundingClientRect();
      e.ind.style.transform = 'translateY(' + (bb.top - nb.top + bb.height / 2 - 8) + 'px)';
      e.ind.style.opacity = '1';
    } else e.ind.style.opacity = '0';
    if (user && changed) fire(e, 'SelectionChanged', { index: i });
  }

  // ---- toasts
  function toast(text, severity, ms) {
    var host = document.getElementById('nf-toasts');
    if (!host) { host = el('div'); host.id = 'nf-toasts'; document.body.appendChild(host); }
    var t = el('div', 'nf-toast');
    t.dataset.sev = severity || 'info';
    var ic = el('span', 'nf-iicon');
    ic.innerHTML = SEV_ICON[severity] || SEV_ICON.info;
    var tx = el('span');
    tx.textContent = text || '';
    t.appendChild(ic);
    t.appendChild(tx);
    host.appendChild(t);
    if (!reduceMotion) t.animate([{ opacity: 0, transform: 'translateY(8px)' }, { opacity: 1, transform: 'none' }], { duration: 167, easing: EASE });
    setTimeout(function () {
      var a = reduceMotion ? null : t.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 150 });
      if (a) a.onfinish = function () { t.remove(); }; else t.remove();
    }, ms || 4000);
  }

  function buildCheck(e, kind) {
    e.node = el('label', 'nf-check');
    e.input = el('input');
    e.input.type = kind;
    var box = el('span', 'nf-box');
    box.innerHTML = kind === 'checkbox' ? CHECK : '<span class="nf-dot"></span>';
    e.textEl = el('span', 'nf-text');
    e.node.appendChild(e.input);
    e.node.appendChild(box);
    e.node.appendChild(e.textEl);
  }

  function radioGroup(e) {
    var p = e.parent ? e.parent.def.id : '';
    return e.def.group ? 'nf-g-' + e.def.group : 'nf-p-' + p;
  }

  function inputTypeFor(f) { return f === 'time' ? 'time' : f === 'datetime' ? 'datetime-local' : 'date'; }

  function labelText(e, v) {
    v = v == null ? '' : tr(String(v));
    e.node.textContent = '';
    (e.markup ? v.split('**') : [v]).forEach(function (t, i) {
      if (!t) return;
      if (i % 2) { var b = el('b'); b.textContent = t; e.node.appendChild(b); }
      else e.node.appendChild(document.createTextNode(t));
    });
  }

  function fillSelect(e) {
    var s = e.input;
    s.textContent = '';
    if (e.sel < 0) {
      var ph = el('option');
      ph.value = '';
      ph.textContent = e.placeholder || '';
      ph.disabled = true;
      ph.selected = true;
      ph.hidden = true;
      s.appendChild(ph);
    }
    e.items.forEach(function (t, i) {
      var o = el('option');
      o.value = String(i);
      o.textContent = t;
      if (i === e.sel) o.selected = true;
      s.appendChild(o);
    });
    e.node.classList.toggle('nf-empty', e.sel < 0);
  }

  function fillList(e) {
    var n = e.node;
    n.textContent = '';
    e.items.forEach(function (t, i) {
      var row = el('div', 'nf-item');
      row.dataset.i = i;
      row.setAttribute('role', 'option');
      row.textContent = t;
      n.appendChild(row);
    });
    paintListSel(e);
  }

  function paintListSel(e) {
    var rows = e.node.children;
    for (var i = 0; i < rows.length; i++) {
      var on = e.selSet.indexOf(i) >= 0;
      rows[i].classList.toggle('nf-on', on);
      rows[i].setAttribute('aria-selected', on ? 'true' : 'false');
    }
    var last = e.selSet[e.selSet.length - 1];
    if (last != null && rows[last]) rows[last].scrollIntoView({ block: 'nearest' });
  }

  function listSelect(e, i, toggle, range) {
    var multi = !!e.def.multiSelect;
    var before = e.selSet.join();
    if (multi && toggle) {
      var at = e.selSet.indexOf(i);
      if (at >= 0) e.selSet.splice(at, 1); else e.selSet.push(i);
      e.anchorIdx = i;
    } else if (multi && range && e.anchorIdx >= 0) {
      e.selSet = [];
      for (var k = Math.min(e.anchorIdx, i); k <= Math.max(e.anchorIdx, i); k++) e.selSet.push(k);
      if (e.selSet[e.selSet.length - 1] !== i) { e.selSet.splice(e.selSet.indexOf(i), 1); e.selSet.push(i); }
    } else {
      e.selSet = [i];
      e.anchorIdx = i;
    }
    paintListSel(e);
    if (e.selSet.join() !== before)
      fire(e, 'SelectedIndexChanged', { index: e.selSet.length ? e.selSet[e.selSet.length - 1] : -1, indices: e.selSet.slice().sort(function (a, b) { return a - b; }) });
  }

  function fillCheckList(e) {
    var n = e.node;
    n.textContent = '';
    e.items.forEach(function (t, i) {
      var row = el('div', 'nf-item nf-citem');
      row.dataset.i = i;
      row.setAttribute('role', 'option');
      var on = e.checked.indexOf(i) >= 0;
      row.setAttribute('aria-checked', on ? 'true' : 'false');
      var box = el('span', 'nf-cbox' + (on ? ' nf-on' : ''));
      var tx = el('span');
      tx.textContent = t;
      row.appendChild(box);
      row.appendChild(tx);
      if (i === e.sel) row.classList.add('nf-on');
      n.appendChild(row);
    });
  }

  // ---- TreeView helpers
  function fillTree(e) {
    var n = e.node, scroll = n.scrollTop;
    n.textContent = '';
    e.flat = [];
    var selKey = e.sel ? e.sel.join('.') : null;
    (function walk(list, path, depth) {
      list.forEach(function (nd, i) {
        nd = nd || {};
        var p = path.concat(i), kids = Array.isArray(nd.children) && nd.children.length;
        var row = el('div', 'nf-tnode');
        row.dataset.i = e.flat.length;
        row.style.paddingLeft = (4 + depth * 16) + 'px';
        row.setAttribute('role', 'treeitem');
        row.setAttribute('aria-level', depth + 1);
        if (kids) row.setAttribute('aria-expanded', nd.expanded ? 'true' : 'false');
        var tw = el('span', 'nf-twisty' + (kids ? (nd.expanded ? ' nf-open' : '') : ' nf-leaf'));
        var ic = el('span', 'nf-ticon');
        setIcon(ic, nd.icon);
        var tx = el('span', 'nf-ttext');
        tx.textContent = typeof nd === 'string' ? nd : nd.text == null ? '' : nd.text;
        row.appendChild(tw);
        row.appendChild(ic);
        row.appendChild(tx);
        if (p.join('.') === selKey) { row.classList.add('nf-on'); row.setAttribute('aria-selected', 'true'); }
        n.appendChild(row);
        e.flat.push({ node: nd, path: p, depth: depth, row: row });
        if (kids && nd.expanded) walk(nd.children, p, depth + 1);
      });
    })(e.nodes, [], 0);
    n.scrollTop = scroll;
    var on = n.querySelector('.nf-tnode.nf-on');
    if (on && e.scrollSel) { on.scrollIntoView({ block: 'nearest' }); e.scrollSel = false; }
  }

  function treeNode(e, path) {
    var list = e.nodes, nd = null;
    for (var i = 0; i < path.length; i++) { nd = list && list[path[i]]; if (!nd) return null; list = nd.children; }
    return nd;
  }

  function treeReveal(e) {
    if (!e.sel) return;
    for (var k = 1; k < e.sel.length; k++) { var p = treeNode(e, e.sel.slice(0, k)); if (p) p.expanded = true; }
    e.scrollSel = true;
  }

  function treeIndex(e) {
    if (!e.sel) return -1;
    var key = e.sel.join();
    for (var i = 0; i < e.flat.length; i++) if (e.flat[i].path.join() === key) return i;
    return -1;
  }

  function treeSelect(e, path) {
    if (e.sel && e.sel.join() === path.join()) return;
    e.sel = path.slice();
    e.scrollSel = true;
    fillTree(e);
    fire(e, 'AfterSelect', { path: path });
  }

  function treeToggle(e, r) {
    r.node.expanded = !r.node.expanded;
    // Collapsing a parent of the selection moves the selection to it (as in WinForms).
    if (!r.node.expanded && e.sel && e.sel.length > r.path.length && e.sel.slice(0, r.path.length).join() === r.path.join()) {
      e.sel = r.path.slice();
      fire(e, 'AfterSelect', { path: r.path });
    }
    fillTree(e);
    fire(e, r.node.expanded ? 'AfterExpand' : 'AfterCollapse', { path: r.path });
  }

  // ---- ListView helpers
  function fillLv(e) {
    var n = e.node;
    n.textContent = '';
    var view = e.view || 'details';
    if (view === 'details') {
      var table = el('table'), thead = el('thead'), tbody = el('tbody'), hr = el('tr');
      var cols = e.cols.length ? e.cols : [{ header: '' }];
      cols.forEach(function (c, i) {
        var th = el('th', 'nf-lvh');
        th.dataset.c = i;
        th.textContent = c.header == null ? '' : c.header;
        if (c.width) th.style.width = num(c.width, 120) + 'px';
        hr.appendChild(th);
      });
      thead.appendChild(hr);
      if (!e.cols.length) thead.classList.add('nf-hidden');
      e.items.forEach(function (it, r) {
        var tr = el('tr', 'nf-lvi');
        tr.dataset.i = r;
        tr.setAttribute('role', 'option');
        cols.forEach(function (_, c) {
          var td = el('td');
          if (c === 0) {
            if (it.icon) { var ic = el('span', 'nf-lvicon'); setIcon(ic, it.icon); td.appendChild(ic); }
            td.appendChild(document.createTextNode(it.text == null ? '' : it.text));
          } else td.textContent = (it.subItems || [])[c - 1] == null ? '' : it.subItems[c - 1];
          tr.appendChild(td);
        });
        tbody.appendChild(tr);
      });
      table.appendChild(thead);
      table.appendChild(tbody);
      n.appendChild(table);
      e.body = n;
    } else {
      var box = el('div', 'nf-lvbox');
      e.items.forEach(function (it, r) {
        var d = el('div', 'nf-lvi');
        d.dataset.i = r;
        d.setAttribute('role', 'option');
        var ic = el('span', 'nf-lvicon');
        setIcon(ic, it.icon);
        var tx = el('div', 'nf-lvtext'), t1 = el('div', 'nf-lvt1');
        t1.textContent = it.text == null ? '' : it.text;
        tx.appendChild(t1);
        if (view === 'tile') (it.subItems || []).slice(0, 2).forEach(function (s) { var t2 = el('div', 'nf-lvt2'); t2.textContent = s == null ? '' : s; tx.appendChild(t2); });
        d.appendChild(ic);
        d.appendChild(tx);
        box.appendChild(d);
      });
      n.appendChild(box);
      e.body = box;
    }
    paintLv(e);
  }

  function paintLv(e) {
    var rows = e.node.querySelectorAll('.nf-lvi');
    for (var i = 0; i < rows.length; i++) {
      var on = e.selSet.indexOf(i) >= 0;
      rows[i].classList.toggle('nf-on', on);
      rows[i].setAttribute('aria-selected', on ? 'true' : 'false');
    }
    var last = e.selSet[e.selSet.length - 1];
    if (last != null && rows[last]) rows[last].scrollIntoView({ block: 'nearest' });
  }

  function lvSelect(e, i, toggle, range) {
    var multi = !!e.def.multiSelect, before = e.selSet.join();
    if (multi && toggle) {
      var at = e.selSet.indexOf(i);
      if (at >= 0) e.selSet.splice(at, 1); else e.selSet.push(i);
      e.anchorIdx = i;
    } else if (multi && range && e.anchorIdx >= 0) {
      e.selSet = [];
      for (var k = Math.min(e.anchorIdx, i); k <= Math.max(e.anchorIdx, i); k++) if (k !== i) e.selSet.push(k);
      e.selSet.push(i);
    } else { e.selSet = [i]; e.anchorIdx = i; }
    paintLv(e);
    if (e.selSet.join() !== before) fire(e, 'SelectedIndexChanged', { selected: e.selSet.slice() });
  }

  // ---- SplitContainer helpers
  function splitDist(e, total) {
    var lo = num(e.def.panel1MinSize, 25), hi = total - SPLITTER - num(e.def.panel2MinSize, 25);
    return clamp(num(e.def.splitterDistance, 200), Math.min(lo, hi), Math.max(lo, hi));
  }

  function splitLayout(e) {
    var vert = e.def.orientation !== 'horizontal';
    e.node.classList.toggle('nf-hsplit', !vert);
    var p1 = e.panels[0], p2 = e.panels[1], bar = e.bar.style;
    var A = vert ? 'left' : 'top', Z = vert ? 'right' : 'bottom', S = vert ? 'width' : 'height';
    var c1 = !!e.def.panel1Collapsed, c2 = !!e.def.panel2Collapsed;
    [p1, p2].forEach(function (p) { if (!p) return; var st = p.node.style; st.left = st.right = st.top = st.bottom = st.width = st.height = ''; st[vert ? 'top' : 'left'] = '0'; st[vert ? 'bottom' : 'right'] = '0'; p.node.classList.remove('nf-hidden'); });
    bar.left = bar.right = bar.top = bar.bottom = bar.width = bar.height = '';
    bar[vert ? 'top' : 'left'] = '0'; bar[vert ? 'bottom' : 'right'] = '0'; bar[S] = SPLITTER + 'px';
    e.bar.classList.toggle('nf-hidden', c1 || c2);
    e.bar.classList.toggle('nf-fixed', !!e.def.isSplitterFixed);
    if (c1 || c2) {
      var show = c1 ? p2 : p1, hide = c1 ? p1 : p2;
      if (hide) hide.node.classList.add('nf-hidden');
      if (show) { show.node.style[A] = '0'; show.node.style[Z] = '0'; }
      return;
    }
    var total = vert ? designW(e) - e.bx : designH(e) - e.by, d = splitDist(e, total), fixed = e.def.fixedPanel || 'none';
    if (fixed === 'panel1') {
      if (p1) { p1.node.style[A] = '0'; p1.node.style[S] = d + 'px'; }
      bar[A] = d + 'px';
      if (p2) { p2.node.style[A] = (d + SPLITTER) + 'px'; p2.node.style[Z] = '0'; }
    } else if (fixed === 'panel2') {
      var w2 = total - d - SPLITTER;
      if (p2) { p2.node.style[Z] = '0'; p2.node.style[S] = w2 + 'px'; }
      bar[Z] = w2 + 'px';
      if (p1) { p1.node.style[A] = '0'; p1.node.style[Z] = (w2 + SPLITTER) + 'px'; }
    } else {
      // Both panels grow with the container, keeping the splitter's share.
      var r = e.ratio != null ? e.ratio : d / Math.max(1, total - SPLITTER);
      var at = 'calc((100% - ' + SPLITTER + 'px) * ' + r + ')';
      if (p1) { p1.node.style[A] = '0'; p1.node.style[S] = at; }
      bar[A] = at;
      if (p2) { p2.node.style[A] = 'calc((100% - ' + SPLITTER + 'px) * ' + r + ' + ' + SPLITTER + 'px)'; p2.node.style[Z] = '0'; }
    }
  }

  function splitDrag(e) {
    e.bar.addEventListener('pointerdown', function (ev) {
      if (e.def.isSplitterFixed || ev.button !== 0) return;
      ev.preventDefault();
      var vert = e.def.orientation !== 'horizontal';
      var box = e.node.getBoundingClientRect(), size = vert ? e.node.clientWidth : e.node.clientHeight;
      var lo = num(e.def.panel1MinSize, 25), hi = size - SPLITTER - num(e.def.panel2MinSize, 25);
      var off = (vert ? ev.clientX : ev.clientY) - e.bar.getBoundingClientRect()[vert ? 'left' : 'top'];
      e.bar.setPointerCapture(ev.pointerId);
      e.node.classList.add('nf-dragging');
      var d = null;
      function move(m) {
        d = clamp((vert ? m.clientX - box.left : m.clientY - box.top) - off, Math.min(lo, hi), Math.max(lo, hi));
        // During the drag the splitter follows the pointer in pixels, whatever the fixed panel.
        var fixed = e.def.fixedPanel || 'none';
        if (fixed === 'panel2') e.def.splitterDistance = d + ((vert ? designW(e) - e.bx : designH(e) - e.by) - size);
        else e.def.splitterDistance = d;
        e.ratio = fixed === 'none' ? d / Math.max(1, size - SPLITTER) : null;
        if (fixed === 'none') e.def.splitterDistance = Math.round(e.ratio * ((vert ? designW(e) - e.bx : designH(e) - e.by) - SPLITTER));
        splitLayout(e);
      }
      function up() {
        e.bar.removeEventListener('pointermove', move);
        e.bar.removeEventListener('pointerup', up);
        e.bar.removeEventListener('pointercancel', up);
        e.node.classList.remove('nf-dragging');
        if (d != null) fire(e, 'SplitterMoved', { distance: num(e.def.splitterDistance, d) });
      }
      e.bar.addEventListener('pointermove', move);
      e.bar.addEventListener('pointerup', up);
      e.bar.addEventListener('pointercancel', up);
    });
  }

  function showNum(e) {
    var dec = num(e.def.decimals, 0);
    e.input.value = Number(e.value).toFixed(dec);
  }

  function paintRange(e) {
    var i = e.input, lo = num(i.min, 0), hi = num(i.max, 100), v = num(i.value, 0);
    var pct = hi > lo ? (v - lo) / (hi - lo) * 100 : 0;
    i.style.setProperty('--nf-pct', pct + '%');
  }

  function paintProgress(e) {
    var d = e.def, lo = num(d.minimum, 0), hi = num(d.maximum, 100), v = num(d.value, 0);
    var pct = hi > lo ? clamp((v - lo) / (hi - lo), 0, 1) * 100 : 0;
    e.bar.style.width = pct + '%';
    e.node.setAttribute('aria-valuenow', v);
  }

  function cellText(v) {
    if (v === true) return '✓';
    if (v === false || v == null) return '';
    return String(v);
  }

  function fillGrid(e) {
    e.thead.textContent = '';
    var hr = el('tr');
    e.cols.forEach(function (c) {
      var th = el('th');
      th.textContent = c.header != null ? c.header : c.name || '';
      if (c.width) th.style.width = c.width + 'px';
      hr.appendChild(th);
    });
    e.thead.appendChild(hr);
    // Big tables: only the rows near the visible part exist (spacer rows keep the scroll height).
    // The range and scroll position are read before the old rows go (the box would shrink and scroll to 0).
    var keepTop = e.node.scrollTop, w = winRange(e, e.node, e.rows.length, 33), cols = Math.max(1, e.cols.length);
    e.tbody.textContent = '';
    var frag = document.createDocumentFragment();
    if (w.from > 0) frag.appendChild(spacerRow(w.from * e.rowH, cols));
    for (var i = w.from; i < w.to; i++) {
      var r = e.rows[i], tr = el('tr');
      tr.dataset.i = i;
      var cells = Array.isArray(r) ? r : [r];
      var count = Math.max(cells.length, e.cols.length);
      for (var c = 0; c < count; c++) {
        var td = el('td');
        td.textContent = cellText(cells[c]);
        if (typeof cells[c] === 'number') td.className = 'nf-numcell';
        tr.appendChild(td);
      }
      frag.appendChild(tr);
    }
    if (w.to < e.rows.length) frag.appendChild(spacerRow((e.rows.length - w.to) * e.rowH, cols));
    e.tbody.appendChild(frag);
    if (w.virtual) e.node.scrollTop = keepTop;
    if (w.virtual) winWatch(e, e.node, function () { fillGrid(e); }, e.tbody);
    paintGridSel(e);
  }

  // ---- windowing for long tables
  var VLIMIT = 300;
  function winRange(e, scroller, n, rowH) {
    if (n <= VLIMIT) return { from: 0, to: n, virtual: false };
    e.rowH = e.rowH || rowH;
    var top = scroller.scrollTop, h = scroller.clientHeight || 800;
    return { from: Math.max(0, Math.floor(top / e.rowH) - 30), to: Math.min(n, Math.ceil((top + h) / e.rowH) + 30), virtual: true };
  }
  function spacerRow(h, cols) {
    var tr = el('tr', 'nf-vpad'), td = el('td');
    td.colSpan = cols;
    td.style.height = h + 'px';
    td.style.padding = '0';
    td.style.border = '0';
    tr.appendChild(td);
    return tr;
  }
  /** Re-renders on scroll (once per frame) and learns the real row height from the first row. */
  function winWatch(e, scroller, refill, body) {
    var first = body.querySelector('tr[data-i]');
    if (first && first.offsetHeight && Math.abs(first.offsetHeight - e.rowH) > 0.5) { e.rowH = first.offsetHeight; requestAnimationFrame(refill); }
    if (e.winWatched) return;
    e.winWatched = true;
    var pending = false;
    scroller.addEventListener('scroll', function () {
      if (pending || (e.rows || e.items || []).length <= VLIMIT) return;
      pending = true;
      requestAnimationFrame(function () { pending = false; refill(); });
    });
  }
  function rowOf(body, i) { return body.querySelector('[data-i="' + i + '"]'); }
  /** Scrolls a (maybe not rendered) row into view in a windowed table. */
  function winReveal(e, scroller, i, refill) {
    var rh = e.rowH || 33, head = 33, top = i * rh, bottom = top + rh + head;
    if (top < scroller.scrollTop) scroller.scrollTop = top;
    else if (bottom > scroller.scrollTop + scroller.clientHeight) scroller.scrollTop = bottom - scroller.clientHeight;
    else return;
    refill();
  }

  // ---- DataGrid editing ("readOnly": false; a column can be "readOnly": true)
  function gridEditable(e, col) { return e.def.readOnly === false && !(e.cols[col] && e.cols[col].readOnly); }
  function firstEditable(e) { for (var c = 0; c < Math.max(1, e.cols.length); c++) if (gridEditable(e, c)) return c; return 0; }

  function gridEdit(e, row, col) {
    var tr = rowOf(e.tbody, row), td = tr && tr.children[col];
    if (!td || td.querySelector('input')) return;
    var old = (e.rows[row] || [])[col];
    if (typeof old === 'boolean') return;
    var inp = el('input', 'nf-cellinput');
    inp.value = old == null ? '' : String(old);
    td.textContent = '';
    td.appendChild(inp);
    inp.focus();
    inp.select();
    var done = false;
    function finish(save) {
      if (done) return;
      done = true;
      if (save && inp.value !== (old == null ? '' : String(old))) {
        var v = typeof old === 'number' && inp.value.trim() !== '' && isFinite(+inp.value) ? +inp.value : inp.value;
        gridCommit(e, row, col, v);
      } else td.textContent = cellText(old);
      e.node.focus();
    }
    inp.addEventListener('keydown', function (ev) {
      ev.stopPropagation();
      if (ev.key === 'Enter') { ev.preventDefault(); finish(true); }
      else if (ev.key === 'Escape') { ev.preventDefault(); finish(false); }
      else if (ev.key === 'Tab') { ev.preventDefault(); finish(true); var n = col + (ev.shiftKey ? -1 : 1); if (n >= 0 && n < Math.max(e.cols.length, 1) && gridEditable(e, n)) gridEdit(e, row, n); }
    });
    inp.addEventListener('blur', function () { finish(true); });
  }

  function gridCommit(e, row, col, value) {
    var r = e.rows[row] = (Array.isArray(e.rows[row]) ? e.rows[row] : [e.rows[row]]).slice();
    r[col] = value;
    var tr = rowOf(e.tbody, row), td = tr && tr.children[col];
    if (td) { td.textContent = cellText(value); td.className = typeof value === 'number' ? 'nf-numcell' : ''; }
    fire(e, 'CellValueChanged', { row: row, col: col, value: value });
  }

  function paintGridSel(e) {
    var rows = e.tbody.querySelectorAll('tr[data-i]');
    for (var i = 0; i < rows.length; i++) rows[i].classList.toggle('nf-on', e.selSet.indexOf(+rows[i].dataset.i) >= 0);
    var last = e.selSet[e.selSet.length - 1];
    if (last == null) return;
    var row = rowOf(e.tbody, last);
    if (row) row.scrollIntoView({ block: 'nearest' });
    else if (e.rows.length > VLIMIT) winReveal(e, e.node, last, function () { fillGrid(e); });
  }

  function gridSelect(e, i, toggle, range) {
    var multi = !!e.def.multiSelect;
    var before = e.selSet.join();
    if (multi && toggle) {
      var at = e.selSet.indexOf(i);
      if (at >= 0) e.selSet.splice(at, 1); else e.selSet.unshift(i);
      e.anchorIdx = i;
    } else if (multi && range && e.anchorIdx >= 0) {
      e.selSet = [i];
      for (var k = Math.min(e.anchorIdx, i); k <= Math.max(e.anchorIdx, i); k++) if (k !== i) e.selSet.push(k);
    } else {
      e.selSet = [i];
      e.anchorIdx = i;
    }
    // Keep the current row last for keyboard navigation, report it first.
    paintGridSel(e);
    if (e.selSet.join() !== before) fire(e, 'SelectionChanged', { selected: e.selSet.slice() });
  }

  function buildTabBar(e) {
    e.bar.textContent = '';
    e.pages = e.kids.filter(function (k) { return k.def.type === 'TabPage'; });
    e.pages.forEach(function (pg, i) {
      var b = el('button', 'nf-tab');
      b.type = 'button';
      b.setAttribute('role', 'tab');
      b.textContent = tr(pg.def.text) || pg.def.id;
      b.dataset.i = i;
      if (pg.def.visible === false && !design) b.classList.add('nf-hidden');
      pg.tab = b;
      if (!design) b.addEventListener('click', function () { selectTab(e, i, true); });
      b.addEventListener('keydown', function (ev) {
        if (ev.key !== 'ArrowRight' && ev.key !== 'ArrowLeft') return;
        var n = (i + (ev.key === 'ArrowRight' ? 1 : -1) + e.pages.length) % e.pages.length;
        selectTab(e, n, true);
        e.pages[n].tab.focus();
      });
      e.bar.appendChild(b);
    });
  }

  function selectTab(e, i, user) {
    if (!e.pages) { e.selected = i; return; }
    i = clamp(i, 0, Math.max(0, e.pages.length - 1));
    var changed = i !== e.selected;
    e.selected = i;
    var tr = e.def.transition;
    if (changed && tr && tr !== 'none' && !design && !reduceMotion && e.pages[i] && e.pages[i].node) {
      var from = tr === 'slide' ? 'translateX(' + (i > (e.prevSel || 0) ? 24 : -24) + 'px)' : tr === 'drill' ? 'scale(.98)' : 'translateY(8px)';
      e.pages[i].node.animate([{ opacity: 0, transform: from }, { opacity: 1, transform: 'none' }], { duration: tr === 'fade' ? 167 : 250, easing: EASE });
    }
    e.prevSel = i;
    e.pages.forEach(function (pg, k) {
      pg.node.classList.toggle('nf-off', k !== i);
      if (pg.tab) { pg.tab.classList.toggle('nf-on', k === i); pg.tab.setAttribute('aria-selected', k === i ? 'true' : 'false'); pg.tab.tabIndex = k === i ? 0 : -1; }
    });
    if (user && changed) {
      fire(e, 'SelectedIndexChanged', { index: i });
      if (e.pages[i]) fire(e.pages[i], 'Enter', {});
    }
  }

  // ------------------------------------------------------------------ layout (anchors and docking)

  function anchorsOf(d) {
    var a = String(d.anchor || 'top,left').toLowerCase().split(/[\s,|]+/);
    return { L: a.indexOf('left') >= 0, R: a.indexOf('right') >= 0, T: a.indexOf('top') >= 0, B: a.indexOf('bottom') >= 0 };
  }

  function dockOf(e) {
    var d = e.def.dock || (TYPES[e.def.type] && TYPES[e.def.type].dockDefault) || 'none';
    return d === 'none' ? null : d;
  }

  function place(e) {
    if (!e.node || e.virtual) return;
    var t = TYPES[e.def.type];
    if (t && (typeof t.ownPlacement === 'function' ? t.ownPlacement(e) : t.ownPlacement)) return;
    if (e.parentEntry && LAYOUT[e.parentEntry.def.type]) {
      // In a StackPanel/FlowLayoutPanel/TableLayoutPanel/SettingsCard: the panel lays it out.
      var fs = e.node.style, fd = e.def;
      e.node.classList.add('nf-flowitem');
      fs.left = fs.top = fs.right = fs.bottom = '';
      fs.width = fd.width != null ? fd.width + 'px' : '';
      fs.height = fd.height != null ? fd.height + 'px' : '';
      // In a StackPanel, anchoring both edges across the stack stretches it (a full-width row in a vertical stack).
      if (e.parentEntry.def.type === 'StackPanel') {
        var fa = anchorsOf(fd), horiz = e.parentEntry.def.orientation === 'horizontal';
        if (!horiz && fd.anchor && fa.L && fa.R) fs.width = '';
        if (horiz && fd.anchor && fa.T && fa.B) fs.height = '';
      }
      if (e.parentEntry.def.type === 'TableLayoutPanel') {
        fs.gridColumn = fd.column != null ? (num(fd.column, 0) + 1) + ' / span ' + num(fd.columnSpan, 1) : '';
        fs.gridRow = fd.row != null ? (num(fd.row, 0) + 1) + ' / span ' + num(fd.rowSpan, 1) : '';
      }
      if (t && t.afterPlace) t.afterPlace(e);
      return;
    }
    if (dockOf(e)) return;   // dockLayout() places docked controls
    var d = e.def, st = e.node.style;
    var A = anchorsOf(d), L = A.L, R = A.R, T = A.T, B = A.B;
    var x = +d.x || 0, y = +d.y || 0;
    var autoW = d.width == null, autoH = d.height == null;
    var w = autoW ? null : +d.width, h = autoH ? null : +d.height;
    // A control without a size keeps the size it had at its design position (measured once),
    // so right/bottom/centre anchors still work; it then grows away from the anchored edge.
    if (autoW && (R || !L)) w = e.mw == null ? null : e.mw;
    if (autoH && (B || !T)) h = e.mh == null ? null : e.mh;
    var pw = e.pw, ph = e.ph;

    st.left = st.right = st.width = '';
    if (w != null && L && R) { st.left = x + 'px'; st.right = (pw - x - w) + 'px'; }
    else if (w != null && R) { st.right = (pw - x - w) + 'px'; if (!autoW) st.width = w + 'px'; }
    else if (w != null && !L) { st.left = 'calc(50% + ' + (x - pw / 2) + 'px)'; if (!autoW) st.width = w + 'px'; }
    else { st.left = x + 'px'; if (!autoW) st.width = w + 'px'; }

    st.top = st.bottom = st.height = '';
    if (h != null && T && B) { st.top = y + 'px'; st.bottom = (ph - y - h) + 'px'; }
    else if (h != null && B) { st.bottom = (ph - y - h) + 'px'; if (!autoH) st.height = h + 'px'; }
    else if (h != null && !T) { st.top = 'calc(50% + ' + (y - ph / 2) + 'px)'; if (!autoH) st.height = h + 'px'; }
    else { st.top = y + 'px'; if (!autoH) st.height = h + 'px'; }
    if (t && t.afterPlace) t.afterPlace(e);
  }

  /**
   * Docked children take their edge in document order (first = outermost) from what is left of the
   * container; "fill" takes the rest. Anchored children are not affected (as in WinForms).
   */
  function dockLayout(container) {
    var kids = container ? container.kids : rootKids;
    var l = 0, t = 0, r = 0, b = 0;
    kids.forEach(function (k) {
      var dock = dockOf(k);
      if (!dock || !k.node || k.virtual) return;
      if (!design && k.def.visible === false) return;
      var st = k.node.style, d = k.def;
      st.left = st.right = st.top = st.bottom = st.width = st.height = '';
      var w = d.width != null ? +d.width : null, h = d.height != null ? +d.height : (TYPES[d.type] && TYPES[d.type].heightDefault) || null;
      if ((dock === 'top' || dock === 'bottom') && h == null) h = k.node.offsetHeight;
      if ((dock === 'left' || dock === 'right') && w == null) w = k.node.offsetWidth;
      switch (dock) {
        case 'top': st.left = l + 'px'; st.right = r + 'px'; st.top = t + 'px'; st.height = h + 'px'; t += h; break;
        case 'bottom': st.left = l + 'px'; st.right = r + 'px'; st.bottom = b + 'px'; st.height = h + 'px'; b += h; break;
        case 'left': st.top = t + 'px'; st.bottom = b + 'px'; st.left = l + 'px'; st.width = w + 'px'; l += w; break;
        case 'right': st.top = t + 'px'; st.bottom = b + 'px'; st.right = r + 'px'; st.width = w + 'px'; r += w; break;
        case 'fill': st.left = l + 'px'; st.right = r + 'px'; st.top = t + 'px'; st.bottom = b + 'px'; break;
      }
    });
  }

  function needsMeasure(e) {
    if (!e.node || e.virtual || dockOf(e) || (e.parentEntry && LAYOUT[e.parentEntry.def.type])) return false;
    var A = anchorsOf(e.def);
    return (e.def.width == null && (A.R || !A.L)) || (e.def.height == null && (A.B || !A.T));
  }

  function measure(e) {
    if (!needsMeasure(e)) return;
    e.mw = e.node.offsetWidth;
    e.mh = e.node.offsetHeight;
    place(e);
  }

  // ------------------------------------------------------------------ building

  var rootKids = [];

  function build(def, parentEl, pw, ph, parentEntry) {
    var t = TYPES[def.type] || { build: function (x) { x.node = el('div'); } };
    var e = { def: def, node: null, input: null, textEl: null, content: null, pw: pw, ph: ph, enabled: true, busy: 0, kids: [],
              parentEntry: parentEntry, parent: parentEntry, parentContent: parentEl, anims: groupAnims(def), virtual: !!t.virtual, bx: 0, by: 0 };
    entries.set(def.id, e);
    (parentEntry ? parentEntry.kids : rootKids).push(e);

    if (t.virtual) {
      // Menu items keep their state on the def; nested items are built with their parent's popup.
      for (var vk in t.defaults || {}) if (def[vk] === undefined) def[vk] = t.defaults[vk];
      if (Array.isArray(def.children)) def.children.forEach(function (c) { build(c, null, 0, 0, e); });
      return e;
    }

    t.build(e);
    var node = e.node;
    node.classList.add('nf-c');
    node.classList.add('nf-t-' + def.type);
    node.id = def.id;

    for (var dk in t.defaults || {}) if (def[dk] === undefined) apply(e, dk, t.defaults[dk], true);
    for (var k in def)
      if (k !== 'id' && k !== 'type' && k !== 'children' && k !== 'events' && k !== 'animations' && k !== 'states' && k !== 'anchor' && k !== 'style' && k !== 'dock' && !LOOK[k])
        apply(e, k, def[k], true);
    applyStyle(e, null);   // with the appearance properties (LOOK)
    place(e);
    if (!design && t.wire) t.wire(e);
    wireCommon(e);
    parentEl.appendChild(node);
    measure(e);
    designDock(e);

    if (t.container && Array.isArray(def.children)) {
      // Children are placed in the container's padding box: design size minus its borders.
      e.bx = node.offsetWidth - node.clientWidth;
      e.by = node.offsetHeight - node.clientHeight;
      var size = t.childSize ? t.childSize(e, designW(e), designH(e))
                             : { w: designW(e) - e.bx, h: designH(e) - e.by };
      def.children.forEach(function (c) { build(c, e.content || node, size.w, size.h, e); });
      dockLayout(e);
    }
    if (t.afterChildren) t.afterChildren(e);
    return e;
  }

  /**
   * The size a docked control has when the form is at its design size: the same docking as
   * dockLayout(), on the design numbers (so its children's anchors work as in WinForms).
   */
  function designDock(e) {
    var dock = dockOf(e);
    if (!dock) return;
    var owner = e.parentEntry || rootAcc;
    var acc = owner.acc || (owner.acc = { l: 0, t: 0, r: 0, b: 0 });
    if (!design && e.def.visible === false) return;
    var cs = getComputedStyle(e.node);
    var mx = (parseFloat(cs.marginLeft) || 0) + (parseFloat(cs.marginRight) || 0);
    var my = (parseFloat(cs.marginTop) || 0) + (parseFloat(cs.marginBottom) || 0);
    var d = e.def, t = TYPES[d.type] || {};
    var h = d.height != null ? +d.height : t.heightDefault || e.node.offsetHeight;
    var w = d.width != null ? +d.width : e.node.offsetWidth;
    var full = { w: e.pw - acc.l - acc.r, h: e.ph - acc.t - acc.b };
    switch (dock) {
      case 'top': case 'bottom': e.dw = full.w - mx; e.dh = h; if (dock === 'top') acc.t += h + my; else acc.b += h + my; break;
      case 'left': case 'right': e.dw = w; e.dh = full.h - my; if (dock === 'left') acc.l += w + mx; else acc.r += w + mx; break;
      case 'fill': e.dw = full.w - mx; e.dh = full.h - my; break;
    }
  }

  function designW(e) { return e.dw != null ? e.dw : e.def.width != null ? +e.def.width : e.pw; }

  function designH(e) { return e.dh != null ? e.dh : e.def.height != null ? +e.def.height : e.ph; }

  var rootAcc = {};

  function groupAnims(def) {
    var g = {};
    (def.animations || []).forEach(function (a) { (g[a.on] = g[a.on] || []).push(a); });
    return g;
  }

  // ---- appearance properties (WinForms ForeColor, BackColor, BackgroundImage, Font, BorderStyle...)
  // Inline longhands under the control's `style`, which still wins (it is the escape hatch).
  var LOOK = { foreColor: 1, backColor: 1, backgroundImage: 1, backgroundImageLayout: 1, font: 1, borderStyle: 1, borderColor: 1, textAlign: 1, opacity: 1 };
  var IMG_LAYOUT = {
    none: ['no-repeat', 'auto', 'left top'], tile: ['repeat', 'auto', 'left top'], center: ['no-repeat', 'auto', 'center'],
    stretch: ['no-repeat', '100% 100%', 'center'], zoom: ['no-repeat', 'contain', 'center']
  };

  function fontFamilyCss(f) {
    f = String(f).trim();
    return /[,"']/.test(f) ? f : '"' + f + '", var(--nf-font)';
  }

  /** CSS declarations (name → value) for a control's (or the form's) appearance properties. */
  function lookCss(d) {
    var c = {};
    if (d.foreColor) c.color = String(d.foreColor);
    if (d.backColor) c['background-color'] = String(d.backColor);
    if (d.backgroundImage) {
      var L = IMG_LAYOUT[d.backgroundImageLayout] || IMG_LAYOUT.tile;
      c['background-image'] = 'url("' + String(d.backgroundImage).replace(/["\\\n]/g, encodeURIComponent) + '")';
      c['background-repeat'] = L[0]; c['background-size'] = L[1]; c['background-position'] = L[2];
    }
    var f = d.font;
    if (f && typeof f === 'object') {
      if (f.family) c['font-family'] = fontFamilyCss(f.family);
      if (+f.size > 0) { c['font-size'] = +f.size + 'px'; c['line-height'] = 'normal'; }
      if (f.bold != null) c['font-weight'] = f.bold ? '700' : '400';
      if (f.italic != null) c['font-style'] = f.italic ? 'italic' : 'normal';
      var dec = [];
      if (f.underline) dec.push('underline');
      if (f.strikeout) dec.push('line-through');
      if (dec.length) c['text-decoration'] = dec.join(' ');
    }
    if (d.borderStyle === 'none') { c['border-style'] = 'none'; c['box-shadow'] = 'none'; }
    else if (d.borderStyle === 'fixedSingle' || d.borderStyle === 'fixed3D') {
      c['border-width'] = '1px'; c['border-style'] = 'solid';
      c['border-color'] = d.borderColor ? String(d.borderColor) : 'var(--nf-ctl-line2)';
      if (d.borderStyle === 'fixed3D') c['box-shadow'] = 'inset 1px 1px 0 rgba(0, 0, 0, .25), inset -1px -1px 0 rgba(255, 255, 255, .12)';
    }
    if (d.borderColor && d.borderStyle !== 'none') c['border-color'] = String(d.borderColor);
    if (d.textAlign === 'left' || d.textAlign === 'center' || d.textAlign === 'right') {
      c['text-align'] = d.textAlign;
      c['justify-content'] = { left: 'flex-start', center: 'center', right: 'flex-end' }[d.textAlign];
    }
    if (d.opacity != null && d.opacity !== '' && isFinite(+d.opacity)) c.opacity = String(Math.max(0, Math.min(1, +d.opacity)));
    return c;
  }

  function applyStyle(e, over) {
    if (!e.node) return;
    var st = e.node.style;
    (e.styleKeys || []).forEach(function (k) { st.removeProperty(cssName(k)); });
    (e.lookKeys || []).forEach(function (k) { st.removeProperty(k); });
    var look = lookCss(e.def);
    e.lookKeys = Object.keys(look);
    e.lookKeys.forEach(function (k) { st.setProperty(k, look[k]); });
    // A coloured button keeps a hover: its colour changes a little (no lift, no glow).
    e.node.classList.toggle('nf-bc', !!e.def.backColor);
    var keys = [];
    [e.def.style, over].forEach(function (src) {
      if (!src) return;
      for (var k in src) {
        if (src[k] == null) continue;
        st.setProperty(cssName(k), cssValue(k, src[k]));
        keys.push(k);
      }
    });
    e.styleKeys = keys;
    e.styleOver = over;
    place(e); // style must not move the control off its anchors
  }

  function setVariant(e, v) {
    var map = VARIANTS[e.def.type] || {};
    if (e.variantCls) e.node.classList.remove(e.variantCls);
    e.variantCls = map[v] || null;
    if (e.variantCls) e.node.classList.add(e.variantCls);
  }

  function apply(e, p, v, initial) {
    if (!NO_TR[p]) v = trDeep(v);
    var t = TYPES[e.def.type];
    if (t && t.set && t.set(e, p, v, initial)) return;
    if (e.virtual) { e.def[p] = v; return; }
    var n = e.node;
    switch (p) {
      case 'text': if (e.textEl) e.textEl.textContent = v == null ? '' : v; break;
      case 'enabled': e.enabled = v !== false; syncDisabled(e); break;
      case 'visible': setVisible(e, v !== false, initial); break;
      case 'tooltip': if (v) n.title = v; else n.removeAttribute('title'); break;
      case 'className':
        (e.cls || []).forEach(function (c) { n.classList.remove(c); });
        e.cls = String(v || '').split(/\s+/).filter(Boolean);
        e.cls.forEach(function (c) { n.classList.add(c); });
        break;
      case 'variant': setVariant(e, v); break;
      case 'wrap': n.classList.toggle('nf-nowrap', v === false); break;
      case 'tabIndex': (e.input || e.focusEl || n).tabIndex = v; break;
      case 'style': applyStyle(e, v); break;
      case 'foreColor': case 'backColor': case 'backgroundImage': case 'backgroundImageLayout': case 'font':
      case 'borderStyle': case 'borderColor': case 'textAlign': case 'opacity':
        if (v == null) delete e.def[p]; else e.def[p] = v;
        applyStyle(e, e.styleOver);
        break;
      case 'dock': e.def.dock = v; place(e); if (e.parentEntry || rootKids.indexOf(e) >= 0) dockLayout(e.parentEntry); break;
      case 'anchor': e.def.anchor = v; e.mw = e.mh = null; place(e); measure(e); break;
      case 'autoScroll': n.classList.toggle('nf-scroll', !!v); break;
      case 'padding': if (!(TYPES[e.def.type] || {}).set || !LAYOUT[e.def.type]) n.style.padding = typeof v === 'number' ? v + 'px' : (v || ''); break;
      case 'headerVisible': if (e.bar) e.bar.classList.toggle('nf-hidden', v === false); break;
      case 'column': case 'row': case 'columnSpan': case 'rowSpan': e.def[p] = v; place(e); break;
      case 'x': case 'y': case 'width': case 'height':
        e.def[p] = v;
        place(e);
        if (dockOf(e)) dockLayout(e.parentEntry);
        if ((p === 'width' || p === 'height') && e.kids.length) {
          var tt = TYPES[e.def.type];
          if (e.dw != null && p === 'width' && (dockOf(e) === 'left' || dockOf(e) === 'right')) e.dw = +v;
          if (e.dh != null && p === 'height' && (dockOf(e) === 'top' || dockOf(e) === 'bottom')) e.dh = +v;
          var size = tt && tt.childSize ? tt.childSize(e, designW(e), designH(e)) : { w: designW(e) - e.bx, h: designH(e) - e.by };
          e.kids.forEach(function (k) { k.pw = size.w; k.ph = size.h; place(k); });
        }
        break;
    }
  }

  function syncDisabled(e) {
    if (!e.node) return;
    var off = !e.enabled || e.busy > 0;
    var t = TYPES[e.def.type];
    if (t && t.container) e.node.inert = off && !design;
    else if (e.node.tagName === 'BUTTON') e.node.disabled = off;
    if (e.input) e.input.disabled = off;
    if (e.up) { e.up.disabled = off; e.down.disabled = off; }
    if (e.focusEl && e.focusEl !== e.input) e.focusEl.tabIndex = off ? -1 : 0;
    e.node.classList.toggle('nf-disabled', off);
    e.node.setAttribute('aria-disabled', off ? 'true' : 'false');
  }

  function setVisible(e, show, initial) {
    if (design) { e.node.classList.toggle('nf-ghost', !show); return; }
    var hidden = e.node.classList.contains('nf-hidden');
    e.def.visible = show;
    if (show === !hidden) return;
    var list = e.anims[show ? 'show' : 'hide'];
    e.wantVisible = show;
    var relayout = function () { if (dockOf(e)) dockLayout(e.parentEntry); };
    if (initial || reduceMotion || !list) { e.node.classList.toggle('nf-hidden', !show); relayout(); return; }
    if (show) {
      e.node.classList.remove('nf-hidden');
      relayout();
      list.forEach(function (a) { play(e.node, a); });
    } else {
      var a = play(e.node, list[0], true);
      if (!a) { e.node.classList.add('nf-hidden'); relayout(); return; }
      a.onfinish = function () { if (!e.wantVisible) { e.node.classList.add('nf-hidden'); relayout(); } a.cancel(); };
    }
  }

  function play(node, a, reverse) {
    if (!a || reduceMotion || !node || !node.animate) return null;
    var p = PRESETS[a.preset];
    var frames = a.keyframes || (p && p.k);
    if (!frames) return null;
    return node.animate(frames, {
      duration: a.duration || (p && p.d) || 200,
      delay: a.delay || 0,
      easing: a.easing || (p && p.e) || EASE,
      iterations: a.iterations || 1,
      direction: reverse ? 'reverse' : 'normal',
      fill: reverse ? 'forwards' : 'backwards'
    });
  }

  // ------------------------------------------------------------------ events

  function wireCommon(e) {
    if (design) return;
    e.node.addEventListener('contextmenu', function (ev) {
      var id = e.def.contextMenu;
      var menu = id && entries.get(id);
      if (!menu || ev.nfMenu) return;
      ev.nfMenu = true;                     // innermost control's menu wins
      ev.preventDefault();
      Menus.context(menu, ev.clientX, ev.clientY, e.def.id);
    });
    var target = e.input || e.focusEl || e.node;
    target.addEventListener('click', function () { (e.anims.click || []).forEach(function (a) { play(e.node, a); }); });
    target.addEventListener('focus', function () { (e.anims.focus || []).forEach(function (a) { play(e.node, a); }); });
    wireInput(e);
    // "flyout": "<id>" on any control: a click opens that Flyout at it (WinUI Button.Flyout).
    e.node.addEventListener('click', function () {
      var f = e.def.flyout && entries.get(e.def.flyout);
      if (!f) return;
      if (openFlyout === f) { hideFlyout(f); return; }
      f.opener = e;
      showFlyout(f, e, null);
    });
  }

  // ---- mouse and keyboard events every control has (sent only when a handler exists: schema or C#)
  function wants(e, ev) { return !!(e.def.events && e.def.events[ev]) || listening.has(e.def.id + ':' + ev); }

  /** The event happened on this control itself, not on a child control inside it (as in WinForms). */
  function ownTarget(e, ev) { var c = ev.target && ev.target.closest ? ev.target.closest('.nf-c') : null; return c === e.node; }

  function mouseData(e, ev, extra) {
    var r = e.node.getBoundingClientRect(), d = {
      x: Math.round(ev.clientX - r.left), y: Math.round(ev.clientY - r.top), button: ev.button, buttons: ev.buttons,
      ctrl: ev.ctrlKey || ev.metaKey, shift: ev.shiftKey, alt: ev.altKey
    };
    for (var k in extra || {}) d[k] = extra[k];
    return d;
  }

  function keyData(ev) { return { key: ev.key, code: ev.code, ctrl: ev.ctrlKey || ev.metaKey, shift: ev.shiftKey, alt: ev.altKey, repeat: ev.repeat }; }

  function wireInput(e) {
    var n = e.node, pendingMove = null;
    n.addEventListener('mousedown', function (ev) { if (ownTarget(e, ev) && wants(e, 'MouseDown')) fire(e, 'MouseDown', mouseData(e, ev, { clicks: ev.detail || 1 })); });
    n.addEventListener('mouseup', function (ev) { if (ownTarget(e, ev) && wants(e, 'MouseUp')) fire(e, 'MouseUp', mouseData(e, ev, { clicks: ev.detail || 1 })); });
    n.addEventListener('mousemove', function (ev) {
      if (!ownTarget(e, ev) || !wants(e, 'MouseMove')) return;
      var first = !pendingMove;
      pendingMove = mouseData(e, ev);
      // At most one MouseMove per frame: the newest position.
      if (first) requestAnimationFrame(function () { var d = pendingMove; pendingMove = null; if (d) fire(e, 'MouseMove', d); });
    });
    n.addEventListener('wheel', function (ev) {
      if (!ownTarget(e, ev) || !wants(e, 'MouseWheel')) return;
      var notches = ev.deltaY / (ev.deltaMode === 1 ? 3 : ev.deltaMode === 2 ? 1 : 100);
      fire(e, 'MouseWheel', mouseData(e, ev, { delta: Math.round(-notches * 120) }));
    }, { passive: true });
    n.addEventListener('mouseenter', function (ev) { if (wants(e, 'MouseEnter')) fire(e, 'MouseEnter', mouseData(e, ev)); });
    n.addEventListener('mouseleave', function (ev) { if (wants(e, 'MouseLeave')) fire(e, 'MouseLeave', mouseData(e, ev)); });
    n.addEventListener('keydown', function (ev) { if (ownTarget(e, ev) && wants(e, 'KeyDown')) fire(e, 'KeyDown', keyData(ev)); });
    n.addEventListener('keyup', function (ev) { if (ownTarget(e, ev) && wants(e, 'KeyUp')) fire(e, 'KeyUp', keyData(ev)); });
    // Validation: when the focus leaves the control (not when it moves inside it).
    n.addEventListener('focusout', function (ev) {
      if (ev.relatedTarget && n.contains(ev.relatedTarget)) return;
      if (wants(e, 'Validating')) fire(e, 'Validating', {});
      else if (wants(e, 'Validated')) fire(e, 'Validated', {});
    });
  }

  // ---- Expander / Flyout helpers
  var EXP_HEAD = 48;
  function expApply(e) {
    e.node.classList.toggle('nf-collapsed', e.def.expanded === false);
    e.head.setAttribute('aria-expanded', e.def.expanded === false ? 'false' : 'true');
    e.node.style.height = '';
    place(e);
    if (e.parentEntry && !LAYOUT[e.parentEntry.def.type]) dockLayout(e.parentEntry);
  }

  // ---- ComboBox list: our own (the browser's popup ignores the theme and looks like a web page)
  var openCombo = null;

  function closeCombo() {
    if (!openCombo) return;
    var c = openCombo;
    openCombo = null;
    c.e.node.classList.remove('nf-open');
    c.pop.remove();
  }

  function pickCombo(i) {
    var e = openCombo && openCombo.e;
    closeCombo();
    if (!e || i < 0 || i >= e.items.length || i === e.sel) return;
    e.input.value = String(i);
    e.input.dispatchEvent(new Event('change', { bubbles: true }));
  }

  function hotCombo(i) {
    var c = openCombo, rows = c.pop.children;
    if (!rows.length) return;
    c.hot = Math.max(0, Math.min(rows.length - 1, i));
    for (var k = 0; k < rows.length; k++) rows[k].classList.toggle('nf-hot', k === c.hot);
    var r = rows[c.hot];
    if (r.offsetTop < c.pop.scrollTop) c.pop.scrollTop = r.offsetTop - 4;
    else if (r.offsetTop + r.offsetHeight > c.pop.scrollTop + c.pop.clientHeight) c.pop.scrollTop = r.offsetTop + r.offsetHeight - c.pop.clientHeight + 4;
  }

  function showCombo(e) {
    closeCombo();
    if (design || e.input.disabled || !e.items.length) return;
    var pop = el('div', 'nf-cbpop'), r = e.node.getBoundingClientRect();
    pop.setAttribute('role', 'listbox');
    e.items.forEach(function (t, i) {
      var row = el('div', 'nf-cbitem' + (i === e.sel ? ' nf-on' : ''));
      row.setAttribute('role', 'option');
      row.textContent = t;
      row.addEventListener('mouseenter', function () { if (openCombo) { pop.querySelectorAll('.nf-hot').forEach(function (x) { x.classList.remove('nf-hot'); }); openCombo.hot = i; } });
      row.addEventListener('click', function () { pickCombo(i); });
      pop.appendChild(row);
    });
    pop.style.left = r.left + 'px';
    pop.style.minWidth = r.width + 'px';
    document.body.appendChild(pop);
    var below = innerHeight - r.bottom - 12, above = r.top - 12, h = Math.min(260, pop.scrollHeight + 2);
    var up = below < h && above > below;
    pop.style.maxHeight = Math.min(260, up ? above : below) + 'px';
    if (up) pop.style.bottom = (innerHeight - r.top + 4) + 'px'; else pop.style.top = (r.bottom + 4) + 'px';
    pop.style.left = Math.max(8, Math.min(r.left, innerWidth - pop.offsetWidth - 8)) + 'px';
    openCombo = { e: e, pop: pop, hot: e.sel };
    e.node.classList.add('nf-open');
    var on = pop.children[e.sel];
    if (on) pop.scrollTop = on.offsetTop - (pop.clientHeight - on.offsetHeight) / 2;
    if (!reduceMotion) pop.animate([{ opacity: 0, transform: 'translateY(' + (up ? 6 : -6) + 'px)' }, { opacity: 1, transform: 'none' }], { duration: 167, easing: EASE });
  }

  function comboKey(e, ev) {
    var k = ev.key, open = openCombo && openCombo.e === e;
    if (!open) {
      if (k === ' ' || k === 'Enter' || k === 'F4' || (ev.altKey && (k === 'ArrowDown' || k === 'ArrowUp'))) { ev.preventDefault(); ev.nfHandled = true; showCombo(e); }
      return;
    }
    if (k === 'Tab') { closeCombo(); return; }
    ev.preventDefault();
    ev.nfHandled = true;
    if (k === 'Escape') { ev.stopPropagation(); closeCombo(); }
    else if (k === 'Enter' || k === ' ' || k === 'F4') pickCombo(openCombo.hot);
    else if (k === 'ArrowDown') hotCombo(openCombo.hot + 1);
    else if (k === 'ArrowUp') hotCombo(openCombo.hot - 1);
    else if (k === 'Home') hotCombo(0);
    else if (k === 'End') hotCombo(e.items.length - 1);
    else if (k.length === 1) {
      for (var n = 1; n <= e.items.length; n++) {
        var i = (openCombo.hot + n) % e.items.length;
        if (e.items[i].toLowerCase().indexOf(k.toLowerCase()) === 0) { hotCombo(i); break; }
      }
    }
  }

  document.addEventListener('mousedown', function (ev) { if (openCombo && !openCombo.pop.contains(ev.target) && !openCombo.e.node.contains(ev.target)) closeCombo(); }, true);
  document.addEventListener('scroll', function (ev) { if (openCombo && ev.target !== openCombo.pop) closeCombo(); }, true);
  addEventListener('resize', closeCombo);
  addEventListener('blur', closeCombo);

  var openFlyout = null;
  function showFlyout(f, target, placement) {
    if (!f || !f.node || design) return;
    if (openFlyout && openFlyout !== f) hideFlyout(openFlyout, true);
    var n = f.node, st = n.style, d = f.def;
    st.position = 'fixed';
    st.width = d.width != null ? d.width + 'px' : '';
    st.height = d.height != null ? d.height + 'px' : '';
    st.left = st.top = st.right = st.bottom = '';
    n.classList.remove('nf-off');
    if (n.parentNode !== document.body) document.body.appendChild(n);   // above everything, not clipped
    var r = target && target.node ? target.node.getBoundingClientRect() : { left: innerWidth / 2, right: innerWidth / 2, top: innerHeight / 3, bottom: innerHeight / 3, width: 0, height: 0 };
    var w = n.offsetWidth, h = n.offsetHeight, gap = 4, x, y;
    switch (placement || d.placement || 'bottom') {
      case 'top': x = r.left; y = r.top - h - gap; break;
      case 'right': x = r.right + gap; y = r.top; break;
      case 'left': x = r.left - w - gap; y = r.top; break;
      case 'center': x = (innerWidth - w) / 2; y = (innerHeight - h) / 2; break;
      default: x = r.left; y = r.bottom + gap;
    }
    st.left = clamp(x, 8, Math.max(8, innerWidth - w - 8)) + 'px';
    st.top = clamp(y, 8, Math.max(8, innerHeight - h - 8)) + 'px';
    openFlyout = f;
    if (!reduceMotion) n.animate([{ opacity: 0, transform: 'translateY(-4px)' }, { opacity: 1, transform: 'none' }], { duration: 167, easing: EASE });
    var first = n.querySelector('input, button, select, textarea, [tabindex="0"]');
    if (first) first.focus();
    fire(f, 'Opened', {});
  }
  function hideFlyout(f, quiet) {
    if (!f || !f.node || f.node.classList.contains('nf-off')) return;
    f.node.classList.add('nf-off');
    if (openFlyout === f) openFlyout = null;
    if (!quiet) fire(f, 'Closed', {});
  }
  document.addEventListener('mousedown', function (ev) {
    if (!openFlyout || openFlyout.node.contains(ev.target)) return;
    if (ev.target.closest && ev.target.closest('.nf-cbpop')) return;   // the list of a ComboBox in the flyout
    if (openFlyout.opener && openFlyout.opener.node && openFlyout.opener.node.contains(ev.target)) return;
    hideFlyout(openFlyout);
  }, true);
  document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape' && openFlyout) { ev.stopPropagation(); hideFlyout(openFlyout); } }, true);

  // ---- ErrorProvider: red frame + icon with the message
  function errMark(e, text) {
    e.node.classList.toggle('nf-invalid', !!text);
    if (e.errIcon) { e.errIcon.remove(); e.errIcon = null; }
    if (!text) return;
    var i = el('span', 'nf-erricon');
    i.textContent = '!';
    i.title = text;
    i.setAttribute('role', 'img');
    i.setAttribute('aria-label', text);
    var n = e.node, host = n.parentNode;
    if (!host) return;
    i.style.left = (n.offsetLeft + n.offsetWidth + 6) + 'px';
    i.style.top = (n.offsetTop + Math.max(0, (n.offsetHeight - 18) / 2)) + 'px';
    host.appendChild(i);
    e.errIcon = i;
  }

  // ---- RichTextBox runs
  function rtbRun(r) {
    var s = el('span');
    s.textContent = r.t == null ? '' : r.t;
    if (r.c) s.style.color = r.c;
    if (r.b) s.style.fontWeight = '600';
    if (r.i) s.style.fontStyle = 'italic';
    return s;
  }

  function rtbAppend(e, m) {
    var box = e.rtb, atEnd = box.scrollTop + box.clientHeight >= box.scrollHeight - 4;
    var runs = document.createDocumentFragment();   // one run, or every run appended in one C# handler
    [].concat(m.append).forEach(function (r) { runs.appendChild(rtbRun(r)); });
    box.appendChild(runs);
    var cut = m.trim || 0;
    while (cut > 0 && box.firstChild) {
      var t = box.firstChild.textContent;
      if (t.length <= cut) { cut -= t.length; box.removeChild(box.firstChild); }
      else { box.firstChild.textContent = t.slice(cut); cut = 0; }
    }
    if (m.scroll !== false && atEnd) box.scrollTop = box.scrollHeight;
  }

  // ---- MaskedTextBox: fill the mask's slots with what was typed
  var MASK_SLOT = '09#L?Aa&C';
  function maskParse(mask) {
    var out = [];
    for (var i = 0; i < (mask || '').length; i++) {
      var c = mask[i];
      if (c === '\\' && i + 1 < mask.length) { out.push({ c: mask[++i], lit: true }); continue; }
      out.push({ c: c, lit: MASK_SLOT.indexOf(c) < 0 });
    }
    return out;
  }
  function maskAccepts(m, ch) {
    switch (m) {
      case '0': case '9': return /[0-9]/.test(ch);
      case '#': return /[0-9+\- ]/.test(ch);
      case 'L': case '?': return /\p{L}/u.test(ch);
      case 'A': case 'a': return /[\p{L}0-9]/u.test(ch);
      default: return true;
    }
  }
  /** Formats raw characters into the mask; returns { text, rejected }. Literals appear as slots fill up. */
  function maskFormat(mask, raw) {
    var p = maskParse(mask), out = '', j = 0, rejected = false;
    for (var i = 0; i < p.length && j < raw.length; i++) {
      if (p[i].lit) { out += p[i].c; if (raw[j] === p[i].c) j++; continue; }
      while (j < raw.length && !maskAccepts(p[i].c, raw[j])) { rejected = true; j++; }
      if (j < raw.length) out += raw[j++];
    }
    if (j < raw.length) rejected = true;
    return { text: out, rejected: rejected };
  }
  function maskRaw(mask, text) {
    var p = maskParse(mask), raw = '';
    for (var i = 0; i < text.length; i++) if (!(p[i] && p[i].lit && text[i] === p[i].c)) raw += text[i];
    return raw;
  }
  function maskPlaceholder(mask, prompt) {
    return maskParse(mask).map(function (x) { return x.lit ? x.c : (prompt || '_'); }).join('');
  }

  // ---- MonthCalendar
  function calDays(e) {
    var loc = navigator.language || 'en', y = e.view.getFullYear(), mo = e.view.getMonth();
    var monday = !/^en-US|^en-CA|^ja|^ko|^zh-TW|^he|^ar|^pt-BR/i.test(loc);
    e.title.textContent = new Intl.DateTimeFormat(loc, { month: 'long', year: 'numeric' }).format(e.view);
    e.grid.textContent = '';
    var names = [], base = new Date(2024, 0, monday ? 1 : 7);   // 1 Jan 2024 = Monday
    for (var d = 0; d < 7; d++) names.push(new Intl.DateTimeFormat(loc, { weekday: 'narrow' }).format(new Date(base.getFullYear(), 0, base.getDate() + d)));
    names.forEach(function (n) { var h = el('span', 'nf-calh'); h.textContent = n; e.grid.appendChild(h); });
    var first = new Date(y, mo, 1), shift = (first.getDay() - (monday ? 1 : 0) + 7) % 7;
    var start = new Date(y, mo, 1 - shift), sel = e.value, today = isoDate(new Date());
    var bold = {}; (e.def.boldedDates || []).forEach(function (s) { bold[s] = 1; });
    for (var k = 0; k < 42; k++) {
      var day = new Date(start.getFullYear(), start.getMonth(), start.getDate() + k), iso = isoDate(day);
      var b = el('button', 'nf-cald');
      b.type = 'button';
      b.tabIndex = -1;
      b.textContent = day.getDate();
      b.dataset.d = iso;
      if (day.getMonth() !== mo) b.classList.add('nf-out');
      if (iso === today) b.classList.add('nf-today');
      if (iso === sel) { b.classList.add('nf-on'); b.setAttribute('aria-selected', 'true'); }
      if (bold[iso]) b.classList.add('nf-bold');
      if ((e.def.minDate && iso < e.def.minDate) || (e.def.maxDate && iso > e.def.maxDate)) b.disabled = true;
      e.grid.appendChild(b);
    }
  }
  function isoDate(d) { return d.getFullYear() + '-' + ('0' + (d.getMonth() + 1)).slice(-2) + '-' + ('0' + d.getDate()).slice(-2); }
  function calPick(e, iso) {
    if ((e.def.minDate && iso < e.def.minDate) || (e.def.maxDate && iso > e.def.maxDate)) return;
    if (e.value === iso) return;
    e.value = iso;
    var p = iso.split('-');
    e.view = new Date(+p[0], +p[1] - 1, 1);
    calDays(e);
    fire(e, 'DateChanged', { value: iso });
  }

  function wantsBusy(e, ev) {
    if (ev === 'TextChanged' || ev === 'ValueChanged' || ev === 'Enter' || ev === 'Leave') return false;   // would block typing
    if (/^(Mouse|Key)/.test(ev)) return false;   // would disable the control under the pointer
    var h = e.def.events && e.def.events[ev];
    return !!(h && typeof h === 'object' && h.busy === true);
  }

  function fire(e, ev, data) {
    if (design) return;
    var cid = ++cidSeq;
    if (e && wantsBusy(e, ev)) {
      e.busy++;
      if (e.def.type === 'Button') e.node.classList.add('nf-busy');
      syncDisabled(e);
      busyByCid.set(cid, e);
    }
    send({ t: 'evt', id: e ? e.def.id : '', ev: ev, cid: cid, data: data });
  }

  function ack(cid) {
    var e = busyByCid.get(cid);
    if (!e) return;
    busyByCid.delete(cid);
    e.busy = Math.max(0, e.busy - 1);
    if (!e.busy && e.node) e.node.classList.remove('nf-busy');
    syncDisabled(e);
  }

  /** A button counts as usable when it is shown, enabled and not busy. */
  function usable(e) {
    if (!e || !e.node || !e.enabled || e.busy) return false;
    for (var p = e; p; p = p.parentEntry) if (p.node && (p.node.classList.contains('nf-hidden') || p.node.classList.contains('nf-off') || !p.enabled)) return false;
    return true;
  }

  // ------------------------------------------------------------------ menus

  var lastMouse = { x: 0, y: 0 };
  document.addEventListener('mousemove', function (ev) { lastMouse.x = ev.clientX; lastMouse.y = ev.clientY; }, true);

  var Menus = (function () {
    var open = [];        // stack of { el, owner }
    var bars = [];

    function itemsOf(e) { return e.kids.filter(function (k) { return k.def.type === 'MenuItem' || k.def.type === 'MenuSeparator'; }); }

    function enabled(k) { return k.def.enabled !== false && k.def.visible !== false; }

    function closeAll() {
      open.forEach(function (o) { o.el.remove(); });
      open = [];
      bars.forEach(function (b) { b.kids.forEach(function (k) { if (k.btn) k.btn.classList.remove('nf-open'); }); });
    }

    function closeFrom(level) {
      while (open.length > level) open.pop().el.remove();
    }

    function popup(owner, x, y, level) {
      closeFrom(level);
      var box = el('div', 'nf-menu');
      box.setAttribute('role', 'menu');
      var rows = [];
      itemsOf(owner).forEach(function (k) {
        if (k.def.visible === false) return;
        if (k.def.type === 'MenuSeparator') { box.appendChild(el('div', 'nf-msep')); return; }
        var row = el('div', 'nf-mi' + (enabled(k) ? '' : ' nf-dis'));
        row.setAttribute('role', 'menuitem');
        row.tabIndex = -1;
        var ck = el('span', 'nf-mck');
        if (k.def.checked) ck.innerHTML = CHECK.replace('var(--nf-accent-fg)', 'currentColor');
        var label = el('span', 'nf-mlabel');
        label.textContent = tr(k.def.text) || k.def.id;
        row.appendChild(ck);
        row.appendChild(label);
        var sub = itemsOf(k).length > 0;
        var key = el('span', 'nf-mkey');
        if (sub) key.innerHTML = ARROW_RIGHT; else key.textContent = k.def.shortcut || '';
        row.appendChild(key);
        row.addEventListener('mouseenter', function () {
          rows.forEach(function (r) { r.classList.remove('nf-act'); });
          row.classList.add('nf-act');
          if (sub && enabled(k)) { var r = row.getBoundingClientRect(); popup(k, r.right - 2, r.top - 4, level + 1); }
          else closeFrom(level + 1);
        });
        row.addEventListener('click', function () {
          if (!enabled(k)) return;
          if (sub) { var r = row.getBoundingClientRect(); popup(k, r.right - 2, r.top - 4, level + 1); return; }
          closeAll();
          fire(k, 'Click', {});
        });
        row.nfItem = k;
        rows.push(row);
        box.appendChild(row);
      });
      document.body.appendChild(box);
      var r = box.getBoundingClientRect();
      box.style.left = Math.max(4, Math.min(x, innerWidth - r.width - 4)) + 'px';
      box.style.top = Math.max(4, Math.min(y, innerHeight - r.height - 4)) + 'px';
      box.nfRows = rows;
      open.push({ el: box, owner: owner });
      if (!reduceMotion) box.animate([{ opacity: 0, transform: 'translateY(-4px)' }, { opacity: 1, transform: 'none' }], { duration: 120, easing: EASE });
      return box;
    }

    function openTop(k) {
      var r = k.btn.getBoundingClientRect();
      closeAll();
      k.btn.classList.add('nf-open');
      popup(k, r.left, r.bottom + 2, 0);
    }

    function buildBar(bar) {
      bars.push(bar);
      bar.node.textContent = '';
      bar.kids.forEach(function (k) {
        if (k.def.type !== 'MenuItem') return;
        var b = el('button', 'nf-mtop');
        b.type = 'button';
        b.setAttribute('role', 'menuitem');
        b.textContent = tr(k.def.text) || k.def.id;
        k.btn = b;
        update(k, 'enabled');
        update(k, 'visible');
        if (!design) {
          b.addEventListener('click', function () {
            if (b.classList.contains('nf-open')) { closeAll(); return; }
            if (itemsOf(k).length) openTop(k); else { closeAll(); fire(k, 'Click', {}); }
          });
          b.addEventListener('mouseenter', function () { if (open.length && !b.classList.contains('nf-open') && itemsOf(k).length) openTop(k); });
        }
        bar.node.appendChild(b);
      });
    }

    function update(k, p) {
      if (!k.btn) return;
      if (p === 'text') k.btn.textContent = tr(k.def.text) || k.def.id;
      if (p === 'enabled') k.btn.disabled = k.def.enabled === false;
      if (p === 'visible') k.btn.classList.toggle('nf-hidden', k.def.visible === false && !design);
    }

    function key(ev) {
      if (!open.length) return false;
      var top = open[open.length - 1].el, rows = top.nfRows || [];
      var cur = rows.findIndex(function (r) { return r.classList.contains('nf-act'); });
      var move = function (d) {
        if (!rows.length) return;
        var i = cur;
        for (var n = 0; n < rows.length; n++) { i = (i + d + rows.length) % rows.length; if (!rows[i].classList.contains('nf-dis')) break; }
        rows.forEach(function (r) { r.classList.remove('nf-act'); });
        rows[i].classList.add('nf-act');
      };
      switch (ev.key) {
        case 'Escape': if (open.length > 1) closeFrom(open.length - 1); else closeAll(); return true;
        case 'ArrowDown': move(1); return true;
        case 'ArrowUp': move(-1); return true;
        case 'ArrowRight': if (cur >= 0) rows[cur].dispatchEvent(new Event('mouseenter')); return true;
        case 'ArrowLeft': if (open.length > 1) closeFrom(open.length - 1); return true;
        case 'Enter': if (cur >= 0) rows[cur].click(); return true;
      }
      return false;
    }

    /** Ctrl+S style shortcuts of enabled menu items. */
    function shortcut(ev) {
      var name = (ev.ctrlKey || ev.metaKey ? 'ctrl+' : '') + (ev.shiftKey ? 'shift+' : '') + (ev.altKey ? 'alt+' : '') + (ev.key.length === 1 ? ev.key.toLowerCase() : ev.key.toLowerCase());
      var hit = null;
      entries.forEach(function (k) {
        if (hit || k.def.type !== 'MenuItem' || !k.def.shortcut) return;
        if (String(k.def.shortcut).toLowerCase().replace(/\s+/g, '') !== name) return;
        for (var p = k; p; p = p.parentEntry) if (p.def.enabled === false || p.def.visible === false) return;
        hit = k;
      });
      if (!hit) return false;
      closeAll();
      fire(hit, 'Click', {});
      return true;
    }

    document.addEventListener('mousedown', function (ev) {
      if (!open.length) return;
      if (ev.target.closest && (ev.target.closest('.nf-menu') || ev.target.closest('.nf-mtop'))) return;
      closeAll();
    }, true);
    window.addEventListener('blur', function () { closeAll(); });
    window.addEventListener('resize', function () { closeAll(); });

    /** A ContextMenu component opened at a point (mouse position when x/y are null). */
    function context(menu, x, y, sourceId) {
      closeAll();
      fire(menu, 'Opening', { source: sourceId });
      popup(menu, x != null ? x : lastMouse.x, y != null ? y : lastMouse.y, 0);
    }

    return { buildBar: buildBar, update: update, key: key, shortcut: shortcut, context: context, closeAll: closeAll, reset: function () { closeAll(); bars = []; }, isOpen: function () { return open.length > 0; } };
  })();

  // ------------------------------------------------------------------ dialogs (MessageBox)

  var Dialogs = (function () {
    var queue = [], current = null;
    var ICONS = {
      information: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10" fill="var(--nf-info)"/><path d="M12 10.5v6M12 7.3v.2" stroke="#fff" stroke-width="2" stroke-linecap="round"/></svg>',
      warning: '<svg viewBox="0 0 24 24"><path d="M12 2.8 22 20.5H2z" fill="var(--nf-warn)" stroke="var(--nf-warn)" stroke-width="1.5" stroke-linejoin="round"/><path d="M12 9v5.5M12 17.2v.2" stroke="#000" stroke-width="2" stroke-linecap="round"/></svg>',
      error: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10" fill="var(--nf-error)"/><path d="M8.5 8.5l7 7M15.5 8.5l-7 7" stroke="#fff" stroke-width="2" stroke-linecap="round"/></svg>',
      question: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10" fill="var(--nf-accent)"/><path d="M9.5 9.3a2.6 2.6 0 1 1 3.6 2.4c-.7.3-1.1.9-1.1 1.6v.7M12 17.2v.2" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round"/></svg>'
    };

    function push(m) { queue.push(m); if (!current) next(); }

    function next() {
      current = queue.shift() || null;
      if (!current) return;
      var m = current;
      Menus.closeAll();
      var scrim = el('div', 'nf-scrim');
      var dlg = el('div', 'nf-dialog');
      dlg.setAttribute('role', 'alertdialog');
      dlg.setAttribute('aria-modal', 'true');
      var body = el('div', 'nf-dbody');
      var head = el('div', 'nf-dhead');
      if (m.icon && ICONS[m.icon]) { var ic = el('span', 'nf-dicon'); ic.innerHTML = ICONS[m.icon]; head.appendChild(ic); }
      var h = el('div', 'nf-dtitle');
      h.textContent = m.title || '';
      head.appendChild(h);
      body.appendChild(head);
      var p = el('div', 'nf-dtext');
      p.textContent = m.text || '';
      if (m.text) body.appendChild(p);
      // Colour / font pickers: OK returns what was picked.
      var collect = m.kind === 'color' ? colorPicker(body, m) : m.kind === 'font' ? fontPicker(body, m) : null;
      if (m.kind) dlg.classList.add('nf-d' + m.kind);
      var foot = el('div', 'nf-dfoot');
      var buttons = (m.buttons || []).map(function (b) {
        var btn = el('button', 'nf-btn' + (b.kind === 'pri' ? ' nf-accent' : ''));
        btn.type = 'button';
        btn.textContent = b.label;
        btn.addEventListener('click', function () { done(b.value === 'OK' && collect ? collect() : b.value); });
        foot.appendChild(btn);
        return btn;
      });
      dlg.appendChild(body);
      dlg.appendChild(foot);
      scrim.appendChild(dlg);
      document.body.appendChild(scrim);
      var prev = document.activeElement;
      root.inert = true;
      var firstInput = m.kind && dlg.querySelector('input');
      (firstInput || buttons[m.focus || 0] || buttons[0]).focus();
      if (!reduceMotion) dlg.animate([{ opacity: 0, transform: 'scale(1.04)' }, { opacity: 1, transform: 'none' }], { duration: 167, easing: EASE });

      function onKey(ev) {
        if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); if (m.escape) done(m.escape); }
        else if (ev.key === 'Enter' && collect && ev.target.tagName === 'INPUT') { ev.preventDefault(); done(collect()); }
        else if (ev.key === 'Tab') {
          // Keep focus inside the dialog.
          var all = [].slice.call(dlg.querySelectorAll('button, input, [tabindex="0"]')).filter(function (x) { return !x.disabled; });
          var i = all.indexOf(document.activeElement);
          ev.preventDefault();
          all[(i + (ev.shiftKey ? -1 : 1) + all.length) % all.length].focus();
        }
      }
      document.addEventListener('keydown', onKey, true);

      function done(value) {
        document.removeEventListener('keydown', onKey, true);
        scrim.remove();
        root.inert = false;
        if (prev && prev.focus) prev.focus();
        send({ t: 'dialogResult', cid: m.cid, value: value });
        next();
      }
    }

    var SWATCHES = ['#000000', '#3b3b3b', '#7a7a7a', '#b5b5b5', '#e6e6e6', '#ffffff',
      '#c42b1c', '#e5534b', '#f7630c', '#ffb900', '#fce100', '#bad80a',
      '#107c10', '#3fb950', '#00b294', '#0099bc', '#0078d4', '#58a6ff',
      '#6f5fd0', '#8764b8', '#b146c2', '#e3008c', '#ea005e', '#7a3b2e'];

    function colorPicker(body, m) {
      var value = /^#[0-9a-f]{6}$/i.test(m.value || '') ? m.value.toLowerCase() : '#6f5fd0';
      var wrap = el('div', 'nf-colorpick'), grid = el('div', 'nf-swatches'), row = el('div', 'nf-colorrow');
      var preview = el('span', 'nf-colorprev'), hex = el('input', 'nf-input'), native = el('input', 'nf-colornative');
      hex.type = 'text'; hex.spellcheck = false; hex.maxLength = 7; hex.setAttribute('aria-label', 'Hex');
      native.type = 'color'; native.setAttribute('aria-label', 'Custom');
      function setColor(c, from) {
        value = c.toLowerCase();
        preview.style.background = value;
        if (from !== hex) hex.value = value;
        if (from !== native) native.value = value;
        [].forEach.call(grid.children, function (b) { b.classList.toggle('nf-on', b.dataset.c === value); });
      }
      SWATCHES.forEach(function (c) {
        var b = el('button', 'nf-swatch');
        b.type = 'button'; b.dataset.c = c; b.style.background = c; b.setAttribute('aria-label', c);
        b.addEventListener('click', function () { setColor(c); });
        grid.appendChild(b);
      });
      hex.addEventListener('input', function () { if (/^#[0-9a-f]{6}$/i.test(hex.value)) setColor(hex.value, hex); });
      native.addEventListener('input', function () { setColor(native.value, native); });
      row.appendChild(preview); row.appendChild(hex); row.appendChild(native);
      wrap.appendChild(grid); wrap.appendChild(row);
      body.appendChild(wrap);
      setColor(value);
      return function () { return value; };
    }

    function fontPicker(body, m) {
      var v = m.value || {}, L = m.labels || {}, fams = m.families || [];
      var cur = { family: v.family || 'Segoe UI', size: +v.size || 14, bold: !!v.bold, italic: !!v.italic };
      var wrap = el('div', 'nf-fontpick'), search = el('input', 'nf-input'), list = el('div', 'nf-list nf-fontlist');
      search.type = 'text'; search.placeholder = L.search || 'Search'; search.spellcheck = false;
      list.tabIndex = 0;
      var side = el('div', 'nf-fontside'), size = el('input', 'nf-input');
      size.type = 'number'; size.min = 6; size.max = 144; size.step = 1; size.value = cur.size;
      function check(label, key) {
        var l = el('label', 'nf-fontchk'), i = el('input');
        i.type = 'checkbox'; i.checked = cur[key];
        i.addEventListener('change', function () { cur[key] = i.checked; paint(); });
        l.appendChild(i); l.appendChild(document.createTextNode(' ' + label));
        return l;
      }
      var sl = el('div', 'nf-fontlbl'); sl.textContent = L.size || 'Size';
      side.appendChild(sl); side.appendChild(size); side.appendChild(check(L.bold || 'Bold', 'bold')); side.appendChild(check(L.italic || 'Italic', 'italic'));
      var sample = el('div', 'nf-fontsample');
      sample.textContent = L.sample || 'AaBbCc 123';
      function fill() {
        var q = search.value.trim().toLowerCase();
        list.textContent = '';
        fams.filter(function (f) { return !q || f.toLowerCase().indexOf(q) >= 0; }).forEach(function (f) {
          var r = el('div', 'nf-item');
          r.textContent = f;
          r.style.fontFamily = '"' + f + '"';
          if (f === cur.family) r.classList.add('nf-on');
          r.addEventListener('mousedown', function () { cur.family = f; fill(); paint(); });
          list.appendChild(r);
        });
        var on = list.querySelector('.nf-on');
        if (on) on.scrollIntoView({ block: 'nearest' });
      }
      function paint() {
        sample.style.fontFamily = '"' + cur.family + '"';
        sample.style.fontSize = cur.size + 'px';
        sample.style.fontWeight = cur.bold ? '700' : '400';
        sample.style.fontStyle = cur.italic ? 'italic' : 'normal';
      }
      search.addEventListener('input', fill);
      size.addEventListener('input', function () { var n = +size.value; if (n >= 6 && n <= 144) { cur.size = n; paint(); } });
      var cols = el('div', 'nf-fontcols'), left = el('div', 'nf-fontleft');
      left.appendChild(search); left.appendChild(list);
      cols.appendChild(left); cols.appendChild(side);
      wrap.appendChild(cols); wrap.appendChild(sample);
      body.appendChild(wrap);
      fill(); paint();
      return function () { return JSON.stringify(cur); };
    }

    return { push: push, isOpen: function () { return !!current; } };
  })();

  // ------------------------------------------------------------------ render

  var statesStale = false;   // rules of removed controls are still in the sheet

  function stateRules(e) {
      var out = [], s = e.def.states;
      if (!s || !e.node) return out;
      var sel = '#' + CSS.escape(e.def.id);
      var map = {
        hover: ':hover:not(:disabled):not(.nf-disabled)',
        pressed: ':active:not(:disabled):not(.nf-disabled)',
        focus: e.input || e.focusEl ? ':focus-within' : ':focus-visible',
        disabled: ':is(:disabled,.nf-disabled)',
        checked: ':has(input:checked)'
      };
      for (var k in s) if (map[k] && s[k]) out.push(sel + map[k] + '{' + decl(s[k]) + '}');
      return out;
  }

  function buildStates() {
    var css = [];
    entries.forEach(function (e) { css = css.concat(stateRules(e)); });
    statesSheet.textContent = css.join('');
    statesStale = false;
  }

  /** The rules of a control added at run time: only those, not the whole sheet again for every row of a list. */
  function addStates(e) {
    var sheet = statesSheet.sheet;
    if (statesStale || !sheet) { buildStates(); return; }
    (function walk(x) {
      stateRules(x).forEach(function (r) { try { sheet.insertRule(r, sheet.cssRules.length); } catch (_) { } });
      x.kids.forEach(walk);
    })(e);
  }

  function render(s, state) {
    schema = s || {};
    var active = document.activeElement && document.activeElement.closest && document.activeElement.closest('.nf-c');
    var focusId = active && active.id;

    closeCombo();
    Menus.reset();
    winButtons = [];
    root.textContent = '';
    // Open flyouts live on <body>; a redraw builds them again.
    [].forEach.call(document.querySelectorAll('body > .nf-flyout'), function (n) { n.remove(); });
    openFlyout = null;
    entries = new Map();
    rootKids = [];
    rootAcc = {};
    busyByCid.clear();

    var de = document.documentElement;
    if (schema.theme) de.setAttribute('data-theme', schema.theme);
    if (schema.accent) de.style.setProperty('--nf-accent', schema.accent); else de.style.removeProperty('--nf-accent');
    // "transparent": the page lets what is behind it show (an embedded form over its host's wallpaper).
    // in the designer a transparent form keeps its theme background (there is nothing behind it to show)
    de.classList.toggle('nf-transparent', !!schema.transparent && !design);
    root.removeAttribute('style');
    var rl = lookCss(schema);
    delete rl.opacity;   // the form's opacity is the window's (Win32), not the page's
    for (var rk in rl) root.style.setProperty(rk, rl[rk]);
    if (schema.style) for (var k in schema.style) if (schema.style[k] != null) root.style.setProperty(cssName(k), cssValue(k, schema.style[k]));

    var W = +schema.width || 800, H = +schema.height || 600;
    (schema.controls || []).forEach(function (d) { build(d, root, W, H, null); });
    dockLayout(null);

    if (state)
      for (var id in state) {
        var e = entries.get(id);
        if (e) for (var p in state[id]) apply(e, p, state[id][p], true);
      }

    buildStates();

    if (focusId && entries.has(focusId)) focusEntry(entries.get(focusId));

    if (!design)
      entries.forEach(function (e) {
        if (e.node && !e.node.classList.contains('nf-hidden')) (e.anims.mount || []).forEach(function (a) { play(e.node, a); });
      });
  }

  // ---- controls added / removed by code while the form runs (Controls.Add / Remove)
  function addControl(def, parentId, index, state) {
    var p = parentId ? entries.get(parentId) : null;
    if (parentId && !p) return;
    var list = p ? (p.def.children = p.def.children || []) : (schema.controls = schema.controls || []);
    if (index == null || index < 0 || index > list.length) index = list.length;
    list.splice(index, 0, def);
    var host = p ? (p.content || p.node) : root, size;
    if (p) {
      var t = TYPES[p.def.type] || {};
      if (p.node && !p.kids.length) { p.bx = p.node.offsetWidth - p.node.clientWidth; p.by = p.node.offsetHeight - p.node.clientHeight; }
      size = t.childSize ? t.childSize(p, designW(p), designH(p)) : { w: designW(p) - p.bx, h: designH(p) - p.by };
    } else size = { w: +schema.width || 800, h: +schema.height || 600 };
    var e = build(def, host, size.w, size.h, p);
    // build() appends: put it at its index among the siblings.
    var kids = p ? p.kids : rootKids;
    kids.splice(kids.indexOf(e), 1);
    kids.splice(Math.min(index, kids.length), 0, e);
    var next = kids[index + 1];
    if (e.node && next && next.node && next.node.parentNode === e.node.parentNode) e.node.parentNode.insertBefore(e.node, next.node);
    if (state) for (var id in state) { var x = entries.get(id); if (x) for (var k in state[id]) apply(x, k, state[id][k], true); }
    dockLayout(p);
    var pt = p && TYPES[p.def.type];
    if (pt && pt.afterChildren) pt.afterChildren(p);
    addStates(e);
    if (e.node && !design) (e.anims.mount || []).forEach(function (a) { play(e.node, a); });
  }

  function removeControl(e) {
    statesStale = true;
    if (openCombo) closeCombo();
    (function drop(x) { x.kids.forEach(drop); entries.delete(x.def.id); })(e);
    if (e.node) e.node.remove();
    var p = e.parentEntry, kids = p ? p.kids : rootKids, list = p ? p.def.children : schema.controls;
    var i = kids.indexOf(e);
    if (i >= 0) kids.splice(i, 1);
    if (list) { var j = list.indexOf(e.def); if (j >= 0) list.splice(j, 1); }
    dockLayout(p);
    var pt = p && TYPES[p.def.type];
    if (pt && pt.afterChildren) pt.afterChildren(p);
  }

  function zOrder(e, front) {
    var p = e.parentEntry, kids = p ? p.kids : rootKids, list = p ? p.def.children : schema.controls;
    kids.splice(kids.indexOf(e), 1);
    if (front) kids.push(e); else kids.unshift(e);
    if (list) { list.splice(list.indexOf(e.def), 1); if (front) list.push(e.def); else list.unshift(e.def); }
    if (e.node && e.node.parentNode) {
      if (front) e.node.parentNode.appendChild(e.node);
      else e.node.parentNode.insertBefore(e.node, e.node.parentNode.firstChild);
    }
    dockLayout(p);
  }

  function devNotice(msg) {
    if (!debug) return;
    var host = document.getElementById('nf-dev');
    if (!host) { host = el('div'); host.id = 'nf-dev'; document.body.appendChild(host); }
    var d = el('div');
    d.textContent = msg;
    d.title = 'Click to dismiss';
    d.onclick = function () { d.remove(); };
    host.appendChild(d);
    setTimeout(function () { d.remove(); }, 10000);
  }

  // ------------------------------------------------------------------ keyboard: menus, accept/cancel, KeyDown

  function formButton(key) {
    var id = schema[key];
    var e = id && entries.get(id);
    return e && e.def.type === 'Button' && usable(e) ? e : null;
  }

  function formKey(ev) {
    if (Dialogs.isOpen()) return;
    if (Menus.key(ev)) { ev.preventDefault(); return; }
    var mods = ev.key === 'Control' || ev.key === 'Shift' || ev.key === 'Alt' || ev.key === 'Meta';
    if (!mods && listening.has('KeyDown')) {
      var t = document.activeElement && document.activeElement.closest && document.activeElement.closest('.nf-c');
      send({ t: 'evt', id: '', ev: 'KeyDown', cid: 0, data: { key: ev.key, code: ev.code, ctrl: ev.ctrlKey || ev.metaKey, shift: ev.shiftKey, alt: ev.altKey, target: t ? t.id : null } });
    }
    if (!mods && Menus.shortcut(ev)) { ev.preventDefault(); return; }
  }
  if (!design) document.addEventListener('keydown', formKey, true);

  // Accept (Enter) and Cancel (Esc) buttons, after controls had their say (bubble phase).
  if (!design) document.addEventListener('keydown', function (ev) {
    if (ev.defaultPrevented || ev.nfHandled || Dialogs.isOpen() || Menus.isOpen()) return;
    var a = document.activeElement;
    if (ev.key === 'Enter' && !ev.shiftKey && !ev.ctrlKey && !ev.altKey) {
      if (a && (a.tagName === 'BUTTON' || a.tagName === 'TEXTAREA' || a.tagName === 'SELECT' || a.getAttribute('role') === 'link')) return;
      var acc = formButton('acceptButton');
      if (acc) { ev.preventDefault(); acc.node.click(); }
    } else if (ev.key === 'Escape') {
      var can = formButton('cancelButton');
      if (can) { ev.preventDefault(); can.node.click(); }
    }
  });

  // A desktop window must not reload, print, zoom or navigate away.
  if (!design) document.addEventListener('keydown', function (ev) {
    var k = ev.key, ctrl = ev.ctrlKey || ev.metaKey;
    var block =
      k === 'F5' || k === 'F3' || k === 'F7' || k === 'BrowserBack' || k === 'BrowserForward' ||
      (ev.altKey && (k === 'ArrowLeft' || k === 'ArrowRight')) ||
      (ctrl && /^[rpfgujhos+=\-0]$/i.test(k)) ||
      (!debug && (k === 'F12' || (ctrl && ev.shiftKey && /^[ijc]$/i.test(k))));
    if (block) ev.preventDefault();
  }, true);
  document.addEventListener('wheel', function (ev) { if (ev.ctrlKey) ev.preventDefault(); }, { passive: false });
  document.addEventListener('mouseup', function (ev) { if (ev.button === 3 || ev.button === 4) ev.preventDefault(); });
  // ---- dropped files: the innermost control with allowDrop, else the form (schema "allowDrop": true).
  // Navigating to a dropped file stays off either way.
  var drops = [], dropSeq = 0, dropMark = null;
  function dropTarget(ev) {
    var n = ev.target && ev.target.closest ? ev.target.closest('.nf-c') : null;
    while (n) {
      var e = entries.get(n.id);
      if (e && e.def.allowDrop && e.enabled !== false) return e;
      n = n.parentElement ? n.parentElement.closest('.nf-c') : null;
    }
    return null;
  }
  function markDrop(node) {
    if (dropMark === node) return;
    if (dropMark) dropMark.classList.remove('nf-dragover');
    dropMark = node;
    if (node) node.classList.add('nf-dragover');
  }
  document.addEventListener('dragover', function (ev) {
    ev.preventDefault();
    if (design) return;
    var t = dropTarget(ev), ok = !!t || !!schema.allowDrop;
    if (ev.dataTransfer) ev.dataTransfer.dropEffect = ok ? 'copy' : 'none';
    markDrop(t ? t.node : ok ? root : null);
  });
  document.addEventListener('dragleave', function (ev) { if (!ev.relatedTarget) markDrop(null); });
  document.addEventListener('drop', function (ev) {
    ev.preventDefault();
    markDrop(null);
    if (design) return;
    var t = dropTarget(ev);
    if (!t && !schema.allowDrop) return;
    var dt = ev.dataTransfer, files = [].slice.call((dt && dt.files) || []);
    var id = ++dropSeq;
    drops.push({ id: id, files: files });
    if (drops.length > 8) drops.shift();
    fire(t, 'DragDrop', {
      drop: id,
      files: files.map(function (f) { return { name: f.name, size: f.size, type: f.type, modified: f.lastModified }; }),
      text: files.length ? null : (dt && dt.getData('text/plain')) || null
    });
  });

  function readDropped(m) {
    var d = drops.filter(function (x) { return x.id === m.drop; })[0], f = d && d.files[m.index];
    if (!f) { send({ t: 'filechunk', cid: m.cid, error: 'The dropped file is no longer available', last: true }); return; }
    f.arrayBuffer().then(function (buf) {
      var bytes = new Uint8Array(buf), CH = 2 * 1024 * 1024;
      if (!bytes.length) { send({ t: 'filechunk', cid: m.cid, data: '', last: true }); return; }
      for (var off = 0; off < bytes.length; off += CH) {
        var part = bytes.subarray(off, Math.min(bytes.length, off + CH)), bin = '';
        for (var i = 0; i < part.length; i += 32768) bin += String.fromCharCode.apply(null, part.subarray(i, i + 32768));
        send({ t: 'filechunk', cid: m.cid, data: btoa(bin), last: off + CH >= bytes.length });
      }
    }, function (err) { send({ t: 'filechunk', cid: m.cid, error: String(err && err.message || err), last: true }); });
  }
  if (!debug) document.addEventListener('contextmenu', function (ev) { if (!(ev.target.closest && ev.target.closest('input,textarea'))) ev.preventDefault(); });

  var resizeTimer = 0;
  if (!design) window.addEventListener('resize', function () {
    if (!listening.has('Resize')) return;
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(function () { send({ t: 'evt', id: '', ev: 'Resize', cid: 0, data: { w: innerWidth, h: innerHeight } }); }, 80);
  });

  // ------------------------------------------------------------------ start

  if (window.external && window.external.receiveMessage) window.external.receiveMessage(onHostMessage);
  render(cfg.schema, cfg.state);
  wireDrag();
  winState(cfg.state0);
  window.addEventListener('resize', function () {
    entries.forEach(function (e) { if (e.def.type === 'NavigationView' && e.items) navSelect(e, e.selected, false); });
  });
  send({ t: 'ready', w: innerWidth, h: innerHeight });

  // Like WinForms, the first control in tab order gets focus (unless Shown/Load chose one).
  if (!design) setTimeout(function () {
    if (document.activeElement && document.activeElement !== document.body) return;
    var first = root.querySelector('input:not(:disabled), textarea:not(:disabled), select:not(:disabled), button:not(:disabled), [tabindex="0"]');
    if (first && first.focus) first.focus();
  }, 0);

  // For tests and Cheren IDE's canvas.
  window.__nfRuntime = {
    render: render,
    entries: function () { return entries; },
    onHostMessage: onHostMessage,
    /** Cheap single-property update (the designer's live drag). */
    set: function (id, p, v) { var e = entries.get(id); if (e) apply(e, p, v, true); },
    /** Re-measures auto-sized controls after a text change. */
    remeasure: function (id) { var e = entries.get(id); if (e && e.node) { e.mw = e.mh = null; place(e); measure(e); } },
    /** The element of a control (a top-level menu item: its button in the bar; nested items: null). */
    node: function (id) { var e = entries.get(id); return e ? (e.node || e.btn || null) : null; },
    /** Index of the TabControl header under a point (page coordinates), or -1. */
    tabAt: function (id, x, y) {
      var e = entries.get(id);
      if (!e || !e.pages) return -1;
      for (var i = 0; i < e.pages.length; i++) {
        var r = e.pages[i].tab && e.pages[i].tab.getBoundingClientRect();
        if (r && x >= r.left && x < r.right && y >= r.top && y < r.bottom) return i;
      }
      return -1;
    },
    /** Shows a TabControl page without raising events (the designer). */
    showTab: function (id, i) { var e = entries.get(id); if (e) selectTab(e, i, false); },
    isDocked: function (id) { var e = entries.get(id); return !!(e && dockOf(e)); }
  };
})();
