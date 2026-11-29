"""Sandrail profiles: a viewer, with sorting, for the car profile's sheets.

Point it at the profiles folder, pick a track's sheet (its files read as one) or All tracks, and sort the runs by up to
three columns with the boxes above the table, or by clicking a header (again to reverse, Shift-click to sort by
another column after it). The car's numbers from ``cars.csv`` are joined onto each run by its fingerprint, as the
Car columns. It reads only, re-reads a sheet when the game adds a row, and never holds a file: see ``sheets.py``.

On the same stack as Matthew's trellis-gui and PyBindery (DearPyGui), but on DearPyGui's own table rather than the
Trellis grid: a viewer needs sorting, frozen columns and only the rows on screen drawn, which that table has, and
none of an editor's cells, save or undo. Its error lines come from trellis-errors when it's installed.

Every column is as wide as its widest cell, over every run and not only those on screen, or its header, whichever is
wider; a long header is angled above the table so the numbers set the width. Right-click a cell to copy it.

    python viewer.py [folder or sheet.csv] [--sheet=All tracks] [--groups=Run,Summary,Car]
                     [--sort=when:desc --sort=track --sort=time s] [--headers=angled|wrapped|one line]
                     [--screenshot=shot.png] [--quit-after=seconds] [--no-settings]
"""

from __future__ import annotations

import json
import os
import sys
import time
from dataclasses import dataclass
from pathlib import Path

import dearpygui.dearpygui as dpg

import sheets

try:  # Matthew's error reporter, shared with trellis-gui; the viewer works without it.
    from trellis_errors import describe_error
except ImportError:  # pragma: no cover - depends on the machine
    describe_error = None

TITLE = "Sandrail profiles"
SETTINGS = Path(os.environ.get("LOCALAPPDATA", str(Path.home()))) / "SandrailProfiles" / "viewer.json"
FONT = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Fonts" / "segoeui.ttf"

#: How often the open sheet (and cars.csv) is checked for new rows, and the folder for new sheets, in seconds.
SHEET_POLL = 0.5
FOLDER_POLL = 2.0

#: The one long column, cut to this width with the whole text on hover.
LONG_COLUMNS = {"differences from the stock car": 300}

#: Room a header keeps right of its label for Dear ImGui's sort arrow (FontSize * 0.65 + FramePadding.x: 15 px at
#: 18 px) and the 2 or 3 it adds after a Shift-click (ItemInnerSpacing.x and a digit: 12 px). A label with less room
#: is cut to "Ce...", every line of it.
SORT_ROOM = 27

#: How headers are laid out (2026-11-25): on one line, wrapped onto up to HEADER_LINES lines, or angled above the
#: table, his pick of the three ("I liked the headers at the 45 degree angle"). Wrapped and angled are only for a
#: header that would otherwise make its column at least NARROWER_BY wider than its cells; the rest stay on one line.
ONE_LINE, WRAPPED, ANGLED = "one line", "wrapped", "angled"
HEADER_STYLES = (ONE_LINE, WRAPPED, ANGLED)
HEADER_LINES = 3
NARROWER_BY = 16


@dataclass
class Fit:
    """How one column is built: its width (the cells' room, without Dear ImGui's padding), its header as shown (lines
    joined by newlines), and whether that header is angled above the table instead."""

    width: float
    label: str
    angled: bool = False


def wrap_header(name: str, room: float, measure, lines: int = HEADER_LINES) -> list[str]:
    """The header's words on at most ``lines`` lines, as narrow as that allows but never narrower than ``room``."""
    words = name.split(" ")

    def wrapped(width: float) -> list[str]:
        out, line = [], ""
        for word in words:
            longer = f"{line} {word}" if line else word
            if line and measure(longer) > width:
                out.append(line)
                line = word
            else:
                line = longer
        return out + [line]

    runs = sorted({measure(" ".join(words[i:j])) for i in range(len(words)) for j in range(i + 1, len(words) + 1)})
    for width in runs:  # a wrap at the width of some run of words; the whole name is one, on one line
        attempt = wrapped(max(width, room))
        if len(attempt) <= lines:
            return attempt
    return [name]


def fit_column(name: str, cells, measure, style: str = ANGLED, cap: float | None = None) -> Fit:
    """A column as wide as its widest cell (every row's, not only those on screen) or its header and sort arrow,
    whichever is wider, the widest cell held to ``cap`` if given. A header that would make the column at least
    NARROWER_BY wider than its cells is wrapped or angled, if the style says to."""
    widest = max((measure(text) for text in cells if text), default=0)
    if cap is not None:
        widest = min(widest, cap)
    one_line = measure(name) + SORT_ROOM
    if style == ONE_LINE or one_line < widest + NARROWER_BY:
        return Fit(max(widest, one_line), name)
    if style == ANGLED:
        return Fit(max(widest, SORT_ROOM), name, angled=True)
    lines = wrap_header(name, widest - SORT_ROOM, measure)
    width = max(widest, max(measure(line) for line in lines) + SORT_ROOM)
    if width > one_line - NARROWER_BY:
        return Fit(one_line, name)
    return Fit(width, "\n".join(lines))


def text_width(text: str) -> float | None:
    """The text's width in the bound font; None until the first frame is drawn, when DearPyGui can measure."""
    size = dpg.get_text_size(text)
    return size[0] if size else None


#: How long the status line says what was copied before it goes back to the sheet's summary, in seconds.
COPIED_FOR = 4.0
#: How much of a copied cell the status line shows (the differences from the stock car run long).
COPIED_SHOWN = 140


DEFAULT_GROUPS = {g: g != sheets.CAR for g in sheets.GROUPS}

#: What the window says where the table goes when there's no sheet to show (2026-11-30): his folder has none whenever
#: the autodriver changes, and the game makes the folder only as it first profiles a car. Either way the sheets show up
#: by themselves once the game writes them.
NO_FOLDER = ("No such folder. The game makes its profiles folder as it first profiles a car (Esc, then Profile), and the "
             "sheets show here by themselves once it does. Or type another folder above, or Browse.")
NO_SHEETS = ("No sheets here yet. The game writes one for each track as it profiles a car (Esc, then Profile), and each "
             "shows here by itself as soon as it's written, its runs as they're driven.")

#: How many columns the boxes above the table sort by, the first the most significant (his ask, 2026-11-25).
SORT_KEYS = 3
NO_COLUMN = "(none)"
UP, DOWN = "\u2191", "\u2193"  # Segoe UI has them; DearPyGui 2.3 loads a font's characters as they're drawn


class Viewer:
    """The window: the folder, its sheets down the left, the chosen one as a sortable table."""

    FOLDER = "folder"
    LIST = "sheet list"
    HOLDER = "table holder"
    STATUS = "status"
    DIALOG = "folder dialog"
    SORT_COLUMN = "sort column {}"
    SORT_WAY = "sort way {}"
    FIT = "fit columns"
    RIGHT_CLICK = "right-click a run"

    def __init__(self, folder: Path, sheet: str | None = None, groups: dict[str, bool] | None = None,
                 settings: Path | None = None, sort: list[tuple[str, bool]] | None = None,
                 headers: str = ANGLED, measure=text_width):
        self.folder = Path(folder)
        self.settings = settings
        self.groups = dict(DEFAULT_GROUPS, **(groups or {}))
        self.headers = headers if headers in HEADER_STYLES else ANGLED
        self.measure = measure  # text -> width in pixels, or None while it can't yet (see text_width)
        self._widths: dict[str, float] = {}  # each text's width, measured once
        self.fits: list[Fit] | None = None  # how the table's columns were built; None: not measured, Dear ImGui's fit
        self.by_hand: dict[str, float] = {}  # widths columns were dragged to before the table was last built
        self._scroll_to = None  # (x, y, frames to wait) after building the table again
        self.entries: list[sheets.TrackSheet] = []
        self.current: sheets.TrackSheet | None = None
        self.table: sheets.Table | None = None
        self.table_id = None
        self.col_ids: list = []
        self.row_ids: list = []
        self.cell_ids: list[list] = []
        self.tip_ids: dict[tuple[int, int], int] = {}
        self.sort_keys: list[tuple[str, bool]] = list(sort or [])[:SORT_KEYS]  # (column, descending), first first
        self._ways = [False] * SORT_KEYS  # each box's way, descending or not, kept while its column is (none)
        self._fresh_table = False
        self._sheet_stamp = None
        self._folder_stamp = None
        self._next_sheet_poll = 0.0
        self._next_folder_poll = 0.0
        self._updated = ""
        self._status_back = None  # when the status line goes back to the summary after saying what was copied
        self._build()
        self.set_folder(self.folder, sheet, sort)

    # ------------------------------------------------------------------ building

    def _build(self) -> None:
        with dpg.window(tag="main"):
            with dpg.group(horizontal=True):
                dpg.add_text("Folder")
                dpg.add_input_text(tag=self.FOLDER, default_value=str(self.folder), width=-230, on_enter=True,
                                   callback=lambda s, a: self.set_folder(Path(a.strip().strip('"'))))
                dpg.add_button(label="Browse...", callback=self._browse)
                dpg.add_button(label="Reload (F5)", callback=lambda: self.reload(force=True))
            with dpg.group(horizontal=True):
                with dpg.child_window(tag=self.LIST, width=250, height=-26):
                    pass
                with dpg.group():
                    with dpg.group(horizontal=True):
                        dpg.add_text("Show")
                        for g in sheets.GROUPS:
                            dpg.add_checkbox(label=g, default_value=self.groups[g], user_data=g,
                                             callback=lambda s, a, u: self.show_group(u, a))
                    with dpg.group(horizontal=True):
                        for k in range(SORT_KEYS):
                            dpg.add_text("Sort by" if k == 0 else "then")
                            dpg.add_combo([NO_COLUMN], tag=self.SORT_COLUMN.format(k), default_value=NO_COLUMN,
                                          width=230, height_mode=dpg.mvComboHeight_Largest,
                                          callback=lambda s, a: self._sort_from_boxes())
                            dpg.add_button(label=UP, tag=self.SORT_WAY.format(k), width=30, user_data=k,
                                           callback=lambda s, a, u: self._turn_way(u))
                            with dpg.tooltip(self.SORT_WAY.format(k)):
                                dpg.add_text("Up: smallest, earliest or A first. Down: largest, latest or Z first.")
                        dpg.add_button(label="Clear", callback=lambda: self.set_sort([]))
                        dpg.add_spacer(width=12)
                        dpg.add_button(label="Fit columns", tag=self.FIT, callback=lambda: self.fit_columns())
                        with dpg.tooltip(self.FIT):
                            dpg.add_text("Every column as wide as its widest cell or its header, over every run, "
                                         "undoing any you've dragged.", wrap=420)
                    with dpg.group(tag=self.HOLDER):
                        pass
            dpg.add_text(tag=self.STATUS)

        with dpg.file_dialog(tag=self.DIALOG, directory_selector=True, show=False, modal=True, width=720,
                             height=460, callback=lambda s, a: self.set_folder(Path(a["file_path_name"]))):
            pass

        with dpg.handler_registry():
            dpg.add_key_press_handler(dpg.mvKey_F5, callback=lambda: self.reload(force=True))

        # Every run's first cell wears this: it spans the row, so a right-click anywhere along the run lands on it, and
        # the column the mouse is over says which cell (the cells' own text never reports a hover: the span takes it)
        with dpg.item_handler_registry(tag=self.RIGHT_CLICK):
            dpg.add_item_clicked_handler(
                button=dpg.mvMouseButton_Right,
                callback=lambda s, a: self.copy_cell(dpg.get_item_user_data(a[1]), self.hovered_column()))

    def _browse(self) -> None:
        start = self.folder if self.folder.is_dir() else Path.home()
        dpg.configure_item(self.DIALOG, default_path=str(start))
        dpg.show_item(self.DIALOG)

    # ------------------------------------------------------------------ the folder

    def set_folder(self, folder: Path, sheet: str | None = None, sort: list[tuple[str, bool]] | None = None) -> None:
        """Look in another folder; a sheet's own path picks its folder and it."""
        if folder.suffix.lower() == ".csv" and not folder.is_dir():
            folder, sheet = folder.parent, folder.name
        self.folder = folder
        dpg.set_value(self.FOLDER, str(folder))
        self._folder_stamp = None
        self.refresh_list()
        wanted = next((e for e in self.entries if sheet and e.holds(sheet)), None)
        self.open_sheet(wanted or self.first_track(), sort)
        self.save_settings()

    def first_track(self) -> sheets.TrackSheet | None:
        """The first track's own sheet, or All tracks if that's all there is (it never is: it needs a track)."""
        return next((e for e in self.entries if not e.everything), self.entries[0] if self.entries else None)

    def refresh_list(self) -> bool:
        """Re-list the folder's sheets if its contents changed; says whether they did."""
        entries = sheets.list_tracks(self.folder)
        there = self.folder.is_dir()  # a missing folder made by the game is a change, before it has a sheet
        stamp = (there, [(e.key, tuple(p.name for p in e.paths)) for e in entries])
        if stamp == self._folder_stamp:
            return False
        self._folder_stamp = stamp
        self.entries = entries
        if self.current is not None:  # the same entry, with any file that's come since (a (2), say)
            self.current = next((e for e in entries if e.key == self.current.key), self.current)
        dpg.delete_item(self.LIST, children_only=True)
        if not there:
            dpg.add_text("No such folder.", parent=self.LIST)
        elif not entries:
            dpg.add_text("No sheets here yet.", parent=self.LIST, wrap=230)
        for e in entries:
            dpg.add_selectable(label=e.label, parent=self.LIST, user_data=e, tag=f"sheet:{e.key}",
                               default_value=self.current is not None and e.key == self.current.key,
                               callback=lambda s, a, u: self.open_sheet(u))
            if e.everything:
                dpg.add_separator(parent=self.LIST)
        return True

    # ------------------------------------------------------------------ a sheet

    def open_sheet(self, sheet: sheets.TrackSheet | None, sort: list[tuple[str, bool]] | None = None) -> None:
        """Show an entry, sorted as the last one was (a column it hasn't is passed over) unless told otherwise."""
        self.current = sheet
        for e in self.entries:
            dpg.set_value(f"sheet:{e.key}", sheet is not None and e.key == sheet.key)
        if sort is not None:
            self.sort_keys = list(sort)[:SORT_KEYS]
        self.table = None
        self._sheet_stamp = None
        self.reload(force=True)
        self.save_settings()

    def _stamp(self):
        if self.current is None:
            return None
        return (tuple(sheets.stamp(p) for p in self.current.paths),
                tuple(sheets.stamp(p) for p in sheets.cars_files(self.folder)))

    def reload(self, force: bool = False) -> bool:
        """Re-read the sheet and cars.csv if either changed (or if forced); says whether it did."""
        stamp = self._stamp()
        if not force and stamp == self._sheet_stamp:
            return False
        self._sheet_stamp = stamp
        if self.current is None:
            self._clear_table()
            if self.entries:
                self.status("Pick a sheet on the left.")
            else:
                there = self.folder.is_dir()
                dpg.add_text(NO_SHEETS if there else NO_FOLDER, parent=self.HOLDER, wrap=640)
                self.status("No sheets in this folder yet." if there else "No such folder.")
            return True
        try:
            table = sheets.load(self.current, self.folder)
        except Exception as exc:  # a file gone or unreadable: say so, keep what's shown
            self.status(self.report(exc, f"Couldn't read {self.current.label}"))
            return True
        old = self.table
        if old is not None and [c.name for c in table.columns] == [c.name for c in old.columns] \
                and len(table.rows) >= len(old.rows):
            self._update_rows(table)
        else:
            self._build_table(table)
        self.sort_rows()
        self._updated = time.strftime("%H:%M:%S")
        self.status()
        return True

    def _clear_table(self) -> None:
        dpg.delete_item(self.HOLDER, children_only=True)
        self.table, self.table_id, self.fits = None, None, None
        self.col_ids, self.row_ids, self.cell_ids, self.tip_ids = [], [], [], {}

    # ------------------------------------------------------------------ widths

    def _width(self, text: str) -> float:
        w = self._widths.get(text)
        if w is None:
            w = self._widths[text] = self.measure(text) or 0
        return w

    def fit(self, table: sheets.Table) -> list[Fit] | None:
        """Each column's width and header, measured over every row; None if text can't be measured yet."""
        if self.measure("0") is None:
            return None
        # Dear ImGui draws no angled header above the frozen columns, so theirs wrap instead
        return [fit_column(c.name, [row[i] for row in table.rows], self._width,
                           WRAPPED if self.headers == ANGLED and i < table.pinned else self.headers,
                           LONG_COLUMNS.get(c.name))
                for i, c in enumerate(table.columns)]

    def dragged(self) -> dict[str, float]:
        """The columns dragged by hand to another width than they were built with, by name: those of this build, and
        the ones before it on this sheet."""
        out = dict(self.by_hand)
        for i, (col_id, f) in enumerate(zip(self.col_ids, self.fits or [])):
            width = dpg.get_item_state(col_id).get("rect_size", [0])[0] if self._shown(i) else 0
            if width and abs(width - f.width) > 1:  # Dear ImGui reports the cells' room, as init_width_or_weight is
                out[self.table.columns[i].name] = width
        return out

    def fit_columns(self) -> None:
        """Fits every column again, the ones dragged by hand too (the Fit columns button)."""
        if self.table is not None and self.table_id is not None:
            self._build_table(self.table, again=True, keep_dragged=False)
            self.sort_rows()

    def _outgrown(self, table: sheets.Table) -> bool:
        """Whether a column not dragged by hand needs more room for these rows than it was built with."""
        if self.fits is None:
            return False
        dragged = self.dragged()
        new = self.fit(table)
        return new is not None and any(n.width > f.width + 0.5 or (n.label, n.angled) != (f.label, f.angled)
                                       for c, f, n in zip(table.columns, self.fits, new) if c.name not in dragged)

    def _build_table(self, table: sheets.Table, again: bool = False, keep_dragged: bool = True) -> None:
        """Builds the table, its columns fitted. Built ``again`` (the same sheet), it keeps the scroll, the marked runs
        and, unless told not to, the widths columns were dragged to: Dear ImGui takes a column's width only as it's
        built, so building again is how a column is fitted to new rows."""
        kept = None
        if again and self.table_id is not None:
            kept = (dpg.get_x_scroll(self.table_id), dpg.get_y_scroll(self.table_id),
                    [r for r, cells in enumerate(self.cell_ids) if dpg.get_value(cells[0])])
        self.by_hand = self.dragged() if again and keep_dragged else {}
        self._clear_table()
        self.table = table
        for k in range(SORT_KEYS):
            dpg.configure_item(self.SORT_COLUMN.format(k), items=[NO_COLUMN] + [c.name for c in table.columns])
        self._show_sort()
        if not table.columns:
            dpg.add_text("This sheet is empty.", parent=self.HOLDER)
            return
        self.fits = self.fit(table)
        # Angled headers are a row of their own above the headers, there while any column has one, shown or not
        angled = self.fits is not None and any(f.angled for f in self.fits)
        self.table_id = dpg.add_table(
            parent=self.HOLDER, header_row=True, sortable=True, sort_multi=True, sort_tristate=False,
            callback=lambda s, a: self._on_sort(a), resizable=True, hideable=False, reorderable=False,
            policy=dpg.mvTable_SizingFixedFit, scrollX=True, scrollY=True, freeze_rows=2 if angled else 1,
            freeze_columns=table.pinned, row_background=True, borders_innerV=True, borders_outerV=True,
            borders_outerH=True, clipper=True, height=-26, width=-1)
        # Dear ImGui always sorts by something, and on a new table's first frame it reports the first column
        # ascending unless a column is marked as the default: so the sort's first column is that default, its
        # arrow in the header, and the report it makes then is passed over (_on_sort), keeping the other two.
        self._fresh_table = True
        primary, descending = self.sort_keys[0] if self.sort_keys else (None, False)
        for i, col in enumerate(table.columns):
            if self.fits is not None:
                f = self.fits[i]
                if col.name in self.by_hand:  # the width it was dragged to, the header as fitted
                    f = self.fits[i] = Fit(self.by_hand[col.name], f.label, f.angled)
                size = dict(label=f.label, width_fixed=True, init_width_or_weight=f.width, angled_header=f.angled,
                            no_header_label=f.angled)
            else:  # until the first frame, when text can be measured: Dear ImGui's own fit, then tick fits it
                long = LONG_COLUMNS.get(col.name)
                size = dict(label=col.name, width_fixed=long is not None, init_width_or_weight=long or 0)
            first = col.name == primary
            self.col_ids.append(dpg.add_table_column(
                parent=self.table_id, user_data=i, enabled=self._shown(i), default_sort=first,
                prefer_sort_descending=first and descending, prefer_sort_ascending=not (first and descending), **size))
        for row in table.rows:
            self._add_row(row)
        if kept:
            for r in kept[2]:
                if r < len(self.cell_ids):
                    dpg.set_value(self.cell_ids[r][0], True)
            if kept[0] or kept[1]:
                self._scroll_to = (kept[0], kept[1], 2)  # once the new table has been drawn and knows its size

    def _add_row(self, row: list[str]) -> None:
        r = len(self.row_ids)
        with dpg.table_row(parent=self.table_id, user_data=r) as row_id:
            cells = []
            for c, text in enumerate(row):
                if c == 0:  # click a run to mark it, to keep your place scrolling sideways; right-click copies a cell
                    cells.append(dpg.add_selectable(label=text, span_columns=True, user_data=r))
                    dpg.bind_item_handler_registry(cells[-1], self.RIGHT_CLICK)
                else:
                    cells.append(dpg.add_text(text))
                    if self.table.columns[c].name in LONG_COLUMNS:
                        with dpg.tooltip(cells[-1]):
                            self.tip_ids[(r, c)] = dpg.add_text(text, wrap=560)
        self.row_ids.append(row_id)
        self.cell_ids.append(cells)

    def hovered_column(self) -> int | None:
        """The shown column the mouse is over, as Dear ImGui has it: anywhere in the column, not only on its text."""
        return next((i for i, col_id in enumerate(self.col_ids)
                     if self._shown(i) and dpg.get_item_state(col_id).get("hovered")), None)

    def copy_cell(self, r: int, c: int | None) -> str | None:
        """Puts run r's cell in column c on the clipboard (a right-click on it), the whole of it as the sheet has it,
        and says so on the status line for a few seconds. No column (the mouse in none) copies nothing."""
        if c is None:
            return None
        row = self.table.rows[r]
        text = row[c] if c < len(row) else ""
        dpg.set_clipboard_text(text)
        shown = text if len(text) <= COPIED_SHOWN else text[:COPIED_SHOWN] + "..."
        name = self.table.columns[c].name
        self.status(f'Copied "{name}" to the clipboard: {shown}' if text
                    else f'Copied "{name}" to the clipboard: it\'s blank')
        self._status_back = time.monotonic() + COPIED_FOR
        return text

    def _update_rows(self, table: sheets.Table) -> None:
        """The same columns: change the cells that changed (a car newly in cars.csv) and add the new runs."""
        if self._outgrown(table):  # a column too narrow for the new rows: built again, fitted to them
            self._build_table(table, again=True)
            return
        old, self.table = self.table, table
        for r, (before, after) in enumerate(zip(old.rows, table.rows)):
            for c, (a, b) in enumerate(zip(before, after)):
                if a != b:
                    self._set_cell(r, c, b)
        for row in table.rows[len(old.rows):]:
            self._add_row(row)

    def _set_cell(self, r: int, c: int, text: str) -> None:
        item = self.cell_ids[r][c]
        if c == 0:
            dpg.configure_item(item, label=text)
        else:
            dpg.set_value(item, text)
        if (r, c) in self.tip_ids:
            dpg.set_value(self.tip_ids[(r, c)], text)

    # ------------------------------------------------------------------ sorting and showing

    def _on_sort(self, specs) -> None:
        """DearPyGui's header clicks: [[column item, 1 or -1], ...], the first the most significant. The first report
        from a table just built is Dear ImGui's own (see _build_table), not a click: the sort's first column, or the
        table's first column if the sort has none here. That one is passed over, keeping the sort's other columns."""
        names = []
        for col_id, direction in specs or []:
            i = dpg.get_item_user_data(col_id)
            names.append((self.table.columns[i].name, direction < 0))
        if self._fresh_table:
            self._fresh_table = False
            here = [c.name for c in self.table.columns]
            built = self.sort_keys[:1] if self.sort_keys and self.sort_keys[0][0] in here else [(here[0], False)]
            if names == built:
                self.sort_rows()
                return
        self.sort_keys = names[:SORT_KEYS]
        self._show_sort()
        self.sort_rows()
        self.save_settings()

    def set_sort(self, keys: list[tuple[str, bool]]) -> None:
        """Sorts by these columns, the first the most significant; none is the file's order. A new first column builds
        the table again, so its header shows the arrow."""
        old = self.sort_keys[:1]
        self.sort_keys = list(keys)[:SORT_KEYS]
        self._show_sort()
        if self.table is not None and self.table_id is not None and self.sort_keys[:1] != old:
            self._build_table(self.table, again=True)
        self.sort_rows()
        self.save_settings()

    sort_by = set_sort

    def _sort_from_boxes(self) -> None:
        """The boxes' columns as the sort, in order, a box left at (none) or naming a column twice passed over."""
        keys = []
        for k in range(SORT_KEYS):
            name = dpg.get_value(self.SORT_COLUMN.format(k))
            if name and name != NO_COLUMN and name not in [n for n, _ in keys]:
                keys.append((name, self._ways[k]))
        self.set_sort(keys)

    def _turn_way(self, k: int) -> None:
        self._ways[k] = not self._ways[k]
        self._sort_from_boxes()

    def _show_sort(self) -> None:
        """The boxes as the sort is: a column and its way each, then (none)."""
        for k in range(SORT_KEYS):
            if k < len(self.sort_keys):
                name, self._ways[k] = self.sort_keys[k]
            else:
                name = NO_COLUMN
            dpg.set_value(self.SORT_COLUMN.format(k), name)
            dpg.configure_item(self.SORT_WAY.format(k), label=DOWN if self._ways[k] else UP)

    def sort_rows(self) -> None:
        if self.table is None or self.table_id is None:
            return
        names = [c.name for c in self.table.columns]
        keys = [(names.index(n), d) for n, d in self.sort_keys if n in names]
        order = sheets.sort_order(self.table, keys)
        dpg.reorder_items(self.table_id, 1, [self.row_ids[i] for i in order])

    def row_order(self) -> list[int]:
        """The file's row index of each row as shown, top to bottom."""
        return [dpg.get_item_user_data(r) for r in dpg.get_item_children(self.table_id, 1)]

    def _shown(self, i: int) -> bool:
        return i < self.table.pinned or self.groups.get(self.table.columns[i].group, True)

    def show_group(self, group: str, shown: bool) -> None:
        self.groups[group] = shown
        if self.table is not None:
            for i, col_id in enumerate(self.col_ids):  # a column's show does nothing in DearPyGui 2.3; enabled hides it
                dpg.configure_item(col_id, enabled=self._shown(i))
        self.save_settings()
        self.status()

    # ------------------------------------------------------------------ polling, status, settings

    def tick(self, now: float) -> None:
        """Called every frame: fit the columns once text can be measured, put the scroll back after building the table
        again, and notice new sheets and new rows."""
        if self.table is not None and self.table_id is not None and self.fits is None and self.measure("0") is not None:
            self._build_table(self.table, again=True)
            self.sort_rows()
        if self._scroll_to is not None:
            x, y, frames = self._scroll_to
            if self.table_id is None:
                self._scroll_to = None
            elif frames > 0:
                self._scroll_to = (x, y, frames - 1)
            else:
                dpg.set_x_scroll(self.table_id, x)
                dpg.set_y_scroll(self.table_id, y)
                self._scroll_to = None
        if self._status_back is not None and now >= self._status_back:
            self.status()
        if now >= self._next_folder_poll:
            self._next_folder_poll = now + FOLDER_POLL
            if self.refresh_list() and (self.current is None
                                        or self.current.key not in [e.key for e in self.entries]):
                # the sheet shown went away, or an empty folder gained its first: show what's there
                self.open_sheet(self.first_track())
        if now >= self._next_sheet_poll:
            self._next_sheet_poll = now + SHEET_POLL
            self.reload()

    def status(self, text: str | None = None) -> None:
        self._status_back = None
        if text is None:
            t = self.table
            if self.current is None or t is None:
                text = ""
            else:
                cars = sum(1 for c in t.columns if c.group == sheets.CAR)
                hidden = sum(1 for i in range(len(t.columns)) if not self._shown(i))
                tracks = sum(1 for e in self.entries if not e.everything)
                where = f"All tracks ({tracks})" if self.current.everything else self.current.label
                bits = [f"{where}: {len(t.rows)} run{'s' if len(t.rows) != 1 else ''}",
                        f"{len(t.columns) - cars} columns" + (f" and {cars} of the car's" if cars else ""),
                        f"{hidden} hidden" if hidden else "",
                        f"read {self._updated}"]
                missing = [n for n, _ in self.sort_keys if n not in [c.name for c in t.columns]]
                if missing:
                    bits.append(f"not sorted by {', '.join(missing)}: this sheet hasn't {'it' if len(missing) == 1 else 'them'}")
                text = ", ".join(b for b in bits if b) + (". Sort with the boxes above, or click a header (Shift-click "
                                                          "adds the next). Right-click a cell to copy it.")
                text += "".join(" " + n for n in t.notes)
        dpg.set_value(self.STATUS, text)

    def report(self, exc: BaseException, action: str) -> str:
        """A short line for the status bar (and the whole report on stderr), the way trellis-gui does it."""
        reason = str(exc) or type(exc).__name__
        if describe_error is not None:
            try:
                d = describe_error(exc).to_dict()
                spec = d.get("type_specific") or {}
                reason = spec.get("strerror") or d.get("message") or reason
                print(describe_error(exc), file=sys.stderr)
            except Exception:
                pass
        return f"{action}: {reason}"

    def save_settings(self) -> None:
        if self.settings is None:
            return
        data = {"folder": str(self.folder), "sheet": self.current.key if self.current else None,
                "groups": self.groups, "sort": [[n, d] for n, d in self.sort_keys]}
        try:
            self.settings.parent.mkdir(parents=True, exist_ok=True)
            self.settings.write_text(json.dumps(data, indent=2), encoding="utf-8")
        except OSError:
            pass


def load_settings(path: Path) -> dict:
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return {}


def parse_args(argv: list[str]) -> dict:
    args = {"path": None, "sheet": None, "groups": None, "sort": None, "screenshot": None, "quit_after": None,
            "settings": True, "headers": None}
    for a in argv:
        if a.startswith("--headers="):
            args["headers"] = a[10:].strip().lower()
        elif a.startswith("--groups="):
            shown = {g.strip().casefold() for g in a[9:].split(",")}
            args["groups"] = {g: g.casefold() in shown for g in sheets.GROUPS}
        elif a.startswith("--sort="):  # once a column, the first the most significant
            name, _, way = a[7:].partition(":")
            args["sort"] = (args["sort"] or []) + [(name, way.strip().lower() == "desc")]
        elif a.startswith("--sheet="):
            args["sheet"] = a[8:]
        elif a.startswith("--screenshot="):
            args["screenshot"] = a[13:]
        elif a.startswith("--quit-after="):
            args["quit_after"] = float(a[13:])
        elif a == "--no-settings":
            args["settings"] = False
        elif not a.startswith("--"):
            args["path"] = a
    return args


def main(argv: list[str] | None = None) -> None:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    saved = load_settings(SETTINGS) if args["settings"] else {}
    folder = Path(args["path"] or saved.get("folder") or sheets.DEFAULT_FOLDER)
    sheet = args["sheet"] or (saved.get("sheet") if not args["path"] else None)
    groups = args["groups"] or saved.get("groups")
    sort = args["sort"] or [(str(n), bool(d)) for n, d in saved.get("sort") or []] or None
    if args["screenshot"] and args["quit_after"] is None:
        args["quit_after"] = 3.0

    dpg.create_context()
    if FONT.is_file():  # the units' ° and ² and the sort boxes' arrows aren't in DearPyGui's own font
        with dpg.font_registry():
            dpg.bind_font(dpg.add_font(str(FONT), 18))
    viewer = Viewer(folder, sheet, groups, SETTINGS if args["settings"] else None, sort, args["headers"] or ANGLED)

    dpg.create_viewport(title=TITLE, width=1500, height=860)
    dpg.setup_dearpygui()
    dpg.show_viewport()
    dpg.set_primary_window("main", True)

    started = time.monotonic()
    shot_at = None
    while dpg.is_dearpygui_running():
        now = time.monotonic()
        viewer.tick(now)
        if args["quit_after"] is not None and now - started >= args["quit_after"]:
            if args["screenshot"] and shot_at is None:
                dpg.output_frame_buffer(file=args["screenshot"])
                shot_at = dpg.get_frame_count()
            elif shot_at is None or dpg.get_frame_count() > shot_at + 5:
                break
        dpg.render_dearpygui_frame()
    dpg.destroy_context()


if __name__ == "__main__":
    main()
