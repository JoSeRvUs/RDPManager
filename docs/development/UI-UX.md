# UI design

## 1. Principles

- The session has priority: everything else is compact and at the edge.
- Every fact is shown once, every action has one place, and it is the same in every window.
- Black, white and grey. Colour only means status, or was chosen by the user.
- Labels, not sentences.

## 2. The airspace rule

The RDP session is a native child window. **Nothing from the app's own window can be drawn on top of it**: no in-window overlays, toasts, or semi-transparent panels.

Allowed:
- **Separate top-level windows:** dialogs, popups and menus. Avalonia popups are separate windows by default, so context menus and flyouts *can* appear over a session. Keep `OverlayPopups = false`.
- Laying UI out **next to** the session (docked panes, a tab strip, a status bar).
- **Swapping** the session view for a snapshot bitmap while a large in-window panel is open (only if ever needed; avoid).

Not allowed:
- Any in-window adorner, toast or panel that overlaps the session area.
- Session-area notifications. Toasts go in the status bar or use Windows notifications.

## 3. Window layout (normal mode)

```
┌──────────────────────────────────────────────────────────────────────────┐
│ ▯ [🔍 Search or connect ]  ● DC01 ×   ● SQL01       ⟳ ⏻ │ ▦ ⛶ │ ⬡ ⚙ ─ □ × │  title bar = tab strip
├──────────────┬───────────────────────────────────────────────────────────┤
│ Connect… ▣ 🗀│                                                           │
│ ▾ Infra    12│                                                           │
│   ▾ AD      2│                 active RDP session                        │
│     ● DC01   │          (native child window, owns this area)            │
│     ○ DC02   │                                                           │
│ ▸ SQL      10│                                                           │
└──────────────┴───────────────────────────────────────────────────────────┘
```

- **Every fact is shown once.** The tab carries a session's name and status; nothing repeats them next to the session.
- **Tabs live in the title bar** (custom chrome, like browsers), which saves vertical space.
  - Every tab is a surface of its own with a status light and the name. The selected one is the brightest, without a
    line or marker.
  - Tabs shrink to 120 px, then the strip scrolls sideways: with the wheel, or with the thin line that then appears
    under the tabs. Scrolling never changes the session; selecting one brings its tab into sight. There is no list or
    dropdown of sessions.
  - Dragging is one movement, as in a browser: along the strip the tab changes places, out of it the session is a window
    that hangs from the pointer by the middle of its title bar, in front of everything until it is let go, and back over the strip it is a tab again, at that place. A session window docks the
    same way when it is carried onto the tabs by its title bar.
- **Side by side:** sessions are round-cornered surfaces, 6 px apart, on whole pixels. Only the active one has an edge, a
  grey line of 2 px that grows outwards into the gap, never over the session; the others have none. No headers. The corners of a live session are cut out of the engine's window.
- **Session controls** are the same everywhere, in groups separated by a short line:

  | | Acts on the session | How it is shown |
  |---|---|---|
  | Main window | Ctrl+Alt+Del, Reconnect, Disconnect | Side by side, Move to new window, Full screen |
  | Its own window | the same | Back to the main window, Full screen |
  | Full-screen bar | the same | Previous and next session, All monitors, Pin |

  In the main window a last group belongs to the app: CyberArk, Settings.
- **Session information:** resting on a tab shows a card directly under it (label and value, a line without a value is not
  there). It has what can't be seen elsewhere: address and port, delay and bandwidth, certificate, how the sign-in is
  protected; after the end when, how long, why with the codes, and whether the computer answers. In a session's own
  window and in full screen the time, user, computer and resolution stand beside its name, and the name shows the same card.
- **CyberArk** (only when switched on in the settings): its mark stands left of Settings, always grey like the other icons; its light is green signed in, amber busy, an empty ring signed out. A click opens its panel, signed in or not: the switch "Use for servers", the accounts as rows (the one in use is selected), Sign in or Refresh and Sign out.
- **Update** (only while there is a newer version): a download icon left of Settings; its light is amber downloading, green ready. Its panel has the version, one action and the release notes; Settings › About shows the same panel.
- **Panels under the title bar** (the session's card, CyberArk, Update) are one kind of surface: 4 px below the bar, 296 px of
  content with 12 px around it, and the same first line (`Controls/PanelHeader`): light, name, one detail at the right. A card is
  flush with the left edge of its tab, a panel with the right edge of its button (`Controls/PanelFlyout`). `PanelTests` measures them.
- **New connection and New folder** are buttons in the pane's header. The "…" menu only has what is rarely needed.
- **Library pane** is docked, resizable and collapsible (Ctrl+B). It never floats over the session.
- **Tree:** every level has the same indent (22 px), however deep. What doesn't fit scrolls sideways; selecting a row
  brings its icon and name into sight. Lines connect each row to its folder and end at the last one; the light of an open
  session sits on that line. The number of connections follows the folder's name.
- **Non-connected tabs** show a status page instead of the RDP view: connecting, failed with the reason, or
  disconnected. There is no session window behind these pages, so normal UI works there. In a small cell the page keeps
  only what happened and Reconnect; the rest is in the tooltip and the tab menu.

## 4. Fullscreen and multi-monitor

- F11 or the tab menu enters fullscreen.
  - The main window becomes borderless on the session's monitor.
  - With *All monitors*, the session spans every monitor.
- **Full-screen bar:** the title bar of a session's own window, hanging centred from the top edge. It is a separate window, so it is allowed to sit over the session.
  - It has the same parts in the same order (§3), then minimise, leave full screen, close. Everything is one click; it
    has no menus or dropdowns. The arrows only show with more than one live session.
  - A session in its own window goes to full screen on the monitor it is on, and back into its own window afterwards.
  - It auto-hides; hovering the top edge reveals it. A click on it neither closes it nor takes the keyboard from the session.
  - Exactly one of these windows exists. There is no overlay sidebar or overlay tab bar.
- Switching tabs in fullscreen happens with the bar's arrows or Ctrl+Tab. The shortcut is captured before the session receives it.

## 5. Library and quick connect

- **Search first.** Type anywhere in the pane to filter. The search covers name, host, tag, folder, user name and CyberArk safe.
- **Tree:** folders with colour dots and a count; drag and drop to move. A server that connects another way than the others shows it behind its name ("directly", or the account). CyberArk has a root of its own only with PSM.
- **Search field** above the tree (Ctrl+K), as wide as the panel, with the button that closes the panel at its end. There is no separate search window:
  - The results take the place of the tree while something is typed.
  - Enter connects; Alt+Enter opens the properties; Esc brings the tree back.
  - A result has the menu of the tree (`Views/ConnectionMenu`) without what changes the tree. Typed hosts have none.
  - Connecting or editing a result brings the tree back at its place: folders open, row selected and in sight. Connecting from
    *Favourites* doesn't move the tree.
  - It also accepts a raw `host[:port]` for quick connect.

## 6. Connection editor and settings

- Dialog windows with a section list on the left and one frame (`Controls/DialogLayout`).
- Every inheritable value shows what it inherits and from where, and can be reset.
- Saving is explicit.

## 7. Accessibility and keyboard

- Every action is reachable by keyboard. The focus order is logical and focus is clearly visible.
- Automation names are set on all controls (screen readers, UI tests).
- Colour is never the only signal: status uses both dot and text.
- High-contrast check at 100%, 150% and 200% scaling.
- **Default shortcuts:**
  - Ctrl+K search
  - Ctrl+N new connection
  - Ctrl+W close tab
  - Ctrl+Tab / Ctrl+Shift+Tab switch tabs
  - F11 fullscreen
  - F5 reconnect
  - Ctrl+B toggle library

## 8. Visual design system

- **Tokens:** colour (surface, layer, accent, status success/warn/error/info, provider badge), spacing (4 px grid), radius, typography (Inter or Segoe UI Variable, with a fixed type ramp), elevation.
- **Themes:** light and dark from tokens. No accent colour: emphasis is white on dark and black on light.
- **Colour means status:** green connected, yellow in progress or attention, red failed or destructive. Nothing else is
  coloured, except the icon and folder colours the user picks. `MonochromeTests` checks this.
- **Type and size:** Segoe UI 16 / 13 / 12; controls, buttons and rows 28 px. One corner radius, 6, for
  controls, surfaces, menus and sessions; 4 inside the 2 px edge of the active session. Distances are steps of 4 px; 6 px lie between a window's edge, its
  panels and its sessions. Dialogs are 480 px wide with a label column of 112, windows with sections 760 with 136, panels
  under the title bar 296. `ConsistencyTests`, `CornerTests` and `WordingTests` check it.
  Fixed-width type only for certificate fingerprints.
- **One icon set** (Fluent System Icons), used everywhere: outlined in the text colour, filled when the user gave the
  icon a colour, because a thin outline carries hardly any.
- **Surfaces instead of frames:** panels, fields and buttons differ from what is behind them by their shade, not by a
  border. A line appears only around the focused field and the active session, around menus, and as the connecting
  lines of the tree.
- **Wording:** labels and fragments, never sentences, no explanations. Nothing that the window already shows, no hint for
  the obvious. A dialog's title names the action ("Delete folder"), its text only the object. A failure is its cause in a
  few words with the number that identifies it ("Unreachable: srv01, port 3389", "Account locked"); Windows' long texts go
  to the log. What matters for security stays, but short ("Certificate changed", "Not encrypted: ..."). `WordingTests`
  checks the windows.
- **Contrast:** secondary text at least 4.5:1 on every surface.
- The tokens are in `Services/DesignTokens.cs`; no colour literals in views, except the theme previews in Settings.
