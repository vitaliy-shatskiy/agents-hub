import type * as React from 'react';

// Agents Hub components. Loaded as a classic script: everything lives on window.AgentsHub.

export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'error';
export type StatusTone = Exclude<Tone, 'neutral'>;
/** Slot in the categorical palette: viz-1 .. viz-8, always assigned in this order. */
export type VizSlot = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;
export type HeatStep = 1 | 2 | 3 | 4 | 5;
export type DiffKind = 'added' | 'removed' | 'changed';
/** solid = built, dashed = planned */
export type BuildState = 'built' | 'planned';
export type IconName = 'exception' | 'info-filled' | 'add' | 'close' | 'remove' | 'checkmark' | 'search' | 'filter' | 'settings' | 'more-options' | 'copy' | 'update' | 'new-window' | 'trash' | 'pencil' | 'download' | 'export' | 'pin-empty' | 'eye' | 'eye-crossed' | 'lock' | 'link' | 'play' | 'pause' | 'stop' | 'run' | 'menu' | 'exit' | 'help' | 'info' | 'ok' | 'success' | 'warning' | 'warning-empty' | 'cancel' | 'exception-empty' | 'time' | 'overtime' | 'hourglass' | 'spinner' | 'spinner-static' | 'unrelated' | 'paused-outline' | 'user' | 'user-hourglass' | 'agents' | 'task' | 'activity' | 'branches' | 'commit' | 'terminal' | 'bell' | 'bookmark' | 'folder' | 'file' | 'article' | 'history' | 'table' | 'code' | 'curly-brackets' | 'compare' | 'changes' | 'comment' | 'tag' | 'connected' | 'disconnected' | 'permission' | 'expand' | 'collapse' | 'expand-all' | 'collapse-all' | 'unfold-more' | 'drag' | 'locate' | 'fullscreen' | 'fullscreen-exit' | 'chevron-down' | 'chevron-up' | 'chevron-left' | 'chevron-right' | 'arrow-up' | 'arrow-down' | 'arrow-left' | 'arrow-right' | 'caret-down' | 'caret-right' | 'pipeline' | 'project' | 'services' | 'calendar' | 'lamp' | 'bug' | 'flag' | 'star-empty' | 'star-filled' | 'cloud' | 'group' | 'undo' | 'redo' | 'import' | 'puzzle' | 'vcs-root' | 'parameters' | 'shield' | 'leaf' | 'arrow-up-right' | 'briefcase';

export interface IconProps { name: IconName; /** Native drawings: 12 in chips and the status bar, 16 default, 20 in the stripe and on touch. */ size?: 12 | 16 | 20; label?: string; className?: string }
export declare const Icon: { (props: IconProps): React.ReactElement; names: IconName[]; sizes(name: IconName): number[] };

export interface KbdProps { /** Keys separated by spaces: "Ctrl K" */ children?: string }
export declare function Kbd(props: KbdProps): React.ReactElement;

export interface ShortcutHint { keys: string; label: React.ReactNode; /** Makes the hint a button that does what the keys do. */ onClick?: () => void }
export interface ShortcutHintsProps { items: ShortcutHint[]; className?: string }
export declare function ShortcutHints(props: ShortcutHintsProps): React.ReactElement;

export interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> { variant?: 'default' | 'primary' | 'ghost' | 'danger'; size?: 'sm' | 'md' | 'touch'; icon?: IconName; iconEnd?: IconName; iconOnly?: boolean; /** Accessible name and tooltip of an icon-only button. */ label?: string; kbd?: string; block?: boolean; /** A write this session may not make, as a sentence ("Read-only session: an agent can look, not change."). The button keeps its place and tab stop, looks disabled (.ah-btn--locked, aria-disabled), says why in its tooltip and aria-description; a click calls onLockedClick and nothing else. */ locked?: string; onLockedClick?: (e: React.MouseEvent) => void }
export declare function Button(props: ButtonProps): React.ReactElement;

export interface InputProps extends Omit<React.InputHTMLAttributes<HTMLInputElement>, 'size'> { label?: string; icon?: IconName; kbd?: string; hint?: string; invalid?: boolean; message?: string; mono?: boolean; size?: 'md' | 'touch' }
export declare function Input(props: InputProps): React.ReactElement;

export interface TextareaProps extends React.TextareaHTMLAttributes<HTMLTextAreaElement> { label?: string; hint?: string; invalid?: boolean; message?: string; /** Mono, for Markdown source. */ mono?: boolean }
export declare function Textarea(props: TextareaProps): React.ReactElement;

export interface SelectProps extends Omit<React.SelectHTMLAttributes<HTMLSelectElement>, 'size'> { label?: string; options: Array<string | { value: string; label: string }>; size?: 'md' | 'touch' }
export declare function Select(props: SelectProps): React.ReactElement;

export interface CheckboxProps extends Omit<React.InputHTMLAttributes<HTMLInputElement>, 'size' | 'type'> { label?: React.ReactNode; hint?: string; size?: 'md' | 'touch' }
export declare function Checkbox(props: CheckboxProps): React.ReactElement;
export declare function Radio(props: CheckboxProps): React.ReactElement;

export interface ChipProps { tone?: Tone; icon?: IconName | false; variant?: 'status' | 'tag'; /** touch: the phone size of a filter chip, a 36px pill with a 44px tap area. */ size?: 'touch'; /** Makes the chip a button: a filter chip, a quick toggle. */ onClick?: () => void; pressed?: boolean; title?: string; className?: string; children?: React.ReactNode }
export declare function Chip(props: ChipProps): React.ReactElement;

export interface BadgeProps { variant?: 'count' | 'new' | 'dot'; tone?: 'neutral' | 'warning' | 'error'; label?: string; className?: string; children?: React.ReactNode }
export declare function Badge(props: BadgeProps): React.ReactElement;

export type TaskStatusValue = 'open' | 'in-progress' | 'blocked' | 'waiting' | 'deferred' | 'watch' | 'done' | 'dropped';
/** A project's color: project-1 .. project-8, assigned in order and never recycled. */
export type ProjectSlot = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;
export interface TaskStatusProps { status: TaskStatusValue; /** Short wording for a table column: "waiting", "deferred 12.10", "deferred 15.01.27" in another year; the full wording becomes the tooltip. */ compact?: boolean; /** The current year, to decide whether a deferred date prints its year. Defaults to today's. */ year?: number; /** Makes the chip the status selector with its own menu of values; "blocked" is listed but disabled. */ onChange?: (status: TaskStatusValue) => void; /** The menu, controlled. */ open?: boolean; defaultOpen?: boolean; onOpenChange?: (open: boolean) => void; /** Values offered in the menu; all eight by default. */ options?: TaskStatusValue[]; align?: 'start' | 'end'; /** Only draws the chevron button; the menu is yours. */ onClick?: () => void; /** Date of a deferred task, printed after the word: "12.10.2026" */ until?: string; /** One line on hover: why a task is blocked. */ title?: string; /** Overrides the word. Avoid: the vocabulary is fixed. */ label?: string; className?: string }
export declare const TaskStatus: { (props: TaskStatusProps): React.ReactElement; statuses: TaskStatusValue[] };
export interface PriorityProps { level: 0 | 1 | 2 | 3 | 4; /** Makes it the priority selector with its own menu, P0 to P4. */ onChange?: (level: 0 | 1 | 2 | 3 | 4) => void; open?: boolean; defaultOpen?: boolean; onOpenChange?: (open: boolean) => void; align?: 'start' | 'end'; /** Only draws the chevron button; the menu is yours. */ onClick?: () => void; className?: string }
export declare function Priority(props: PriorityProps): React.ReactElement;
export interface FreshnessProps { /** For a fact: fresh, check (stale: a cited source changed since verified_at; "check" is the word the agents read), retired. */ state: 'fresh' | 'check' | 'stale' | 'retired'; /** No fill, the word in text-secondary: for fresh in a table column. */ quiet?: boolean; /** The reason, on hover. */ title?: string; /** The age, printed after the word: "38 min" */ children?: React.ReactNode; className?: string }
export declare function Freshness(props: FreshnessProps): React.ReactElement;

export interface SessionChipProps { id: string; state?: 'active' | 'idle' | 'waiting' | 'error' | 'offline'; showState?: boolean; stateLabel?: string; title?: string; onClick?: () => void; className?: string }
export declare function SessionChip(props: SessionChipProps): React.ReactElement;

export interface StripeItem { id?: string; icon?: IconName; label?: string; kbd?: string; badge?: boolean | number; /** A place kept for a screen that comes later: dim, not pressable. */ soon?: boolean; /** Opens a menu instead of a tool window: aria-haspopup, and aria-expanded from `open`. */ menu?: boolean; open?: boolean; separator?: boolean }
export interface ToolStripeProps { items: StripeItem[]; bottomItems?: StripeItem[]; /** The open tool windows: one id, or several (left, right, bottom). */ active?: string | string[] | null; /** The active item whose tool window holds keyboard focus. */ focused?: string | null; onSelect?: (id: string) => void; label?: string; className?: string }
export declare function ToolStripe(props: ToolStripeProps): React.ReactElement;

export interface ToolWindowProps { /** Omit for an island whose header holds only tabs; then give label. */ title?: React.ReactNode; label?: string; /** Phone: a 48px header with a 16px title. */ touch?: boolean; /** Puts a back button in front of the title: the view was pushed on a stack. */ onBack?: () => void; backLabel?: string; /** The body does not scroll: its children are a column and scroll on their own. */ stack?: boolean; count?: number | string; /** Icon in front of the title. */ icon?: IconName; /** Colors the icon; warning and error also color the count. */ tone?: StatusTone; collapsible?: boolean; collapsed?: boolean; defaultCollapsed?: boolean; onCollapsedChange?: (collapsed: boolean) => void; /** One line shown in the header while collapsed. */ summary?: React.ReactNode; tabs?: React.ReactNode; actions?: React.ReactNode; footer?: React.ReactNode; ruled?: boolean; className?: string; style?: React.CSSProperties; children?: React.ReactNode }
export declare function ToolWindow(props: ToolWindowProps): React.ReactElement;

export interface TabItem { /** The record's project is unconfirmed: a hollow square instead of its colour. */ unconfirmed?: boolean; id: string; label: string; icon?: IconName; count?: number | string; closable?: boolean; /** Record id in mono before the label: "DM-142" */ code?: string; /** Project badge square. */ project?: ProjectSlot; /** Adds the Work marker. */ work?: boolean; /** Italic: a preview tab, replaced by the next record opened. */ preview?: boolean }
export interface TabBarProps { tabs: TabItem[]; active?: string; onSelect?: (id: string) => void; onClose?: (id: string) => void; label?: string; className?: string }
export declare function TabBar(props: TabBarProps): React.ReactElement;

export interface StatusItem { id?: string; icon?: IconName; label?: React.ReactNode; tone?: StatusTone; mono?: boolean; title?: string; /** 0..1 */ progress?: number; onClick?: () => void }
export interface StatusBarProps { left?: StatusItem[]; right?: StatusItem[]; className?: string }
export declare function StatusBar(props: StatusBarProps): React.ReactElement;

export interface BreadcrumbItem { id: string; label: React.ReactNode; icon?: IconName; mono?: boolean }
export interface BreadcrumbProps { items: BreadcrumbItem[]; onSelect?: (id: string) => void; label?: string; className?: string }
export declare function Breadcrumb(props: BreadcrumbProps): React.ReactElement;

export interface SplitPaneProps { first?: React.ReactNode; second?: React.ReactNode; /** Two children can stand in for first and second. */ children?: React.ReactNode; /** Which pane holds the px size. Default first. */ sized?: 'first' | 'second'; /** The pane (or both) whose ToolWindow is collapsed. */ collapsed?: 'first' | 'second' | 'both' | null; direction?: 'row' | 'column'; /** Size of the first pane in px. */ size?: number; defaultSize?: number; onSize?: (px: number) => void; min?: number; max?: number; /** The other pane never gets smaller than this (px, default 120): max is also capped by the room of the split. */ otherMin?: number; label?: string; className?: string; style?: React.CSSProperties }
export declare function SplitPane(props: SplitPaneProps): React.ReactElement;
export interface PaneHandleProps { /** The size of the pane it resizes, px; or getSize when the pane has no size of its own yet. */ size?: number; getSize?: () => number; onSize?: (px: number) => void; /** Double-click or Enter: the pane's default. */ onReset?: () => void; min?: number; max?: number; /** end: the handle is at the end of the pane (a left column, an upper pane); start: at its start (a right column). */ edge?: 'end' | 'start'; orientation?: 'vertical' | 'horizontal'; label: string; title?: string; /** Docs and still frames. */ dragging?: boolean; hover?: boolean; className?: string; style?: React.CSSProperties }
export declare function PaneHandle(props: PaneHandleProps): React.ReactElement;
export interface TooltipLayerProps { /** Docs and still frames: show the tooltip of the element this selector finds. */ demo?: string; demoDelay?: number }
export declare function TooltipLayer(props: TooltipLayerProps): React.ReactElement;
export interface OpenButtonProps { /** "Open DM-142" */ label?: string; /** Default "Open (Enter)". */ tip?: string; onOpen?: (e: React.MouseEvent) => void; className?: string }
export declare function OpenButton(props: OpenButtonProps): React.ReactElement;
export interface CopyButtonProps { text: string | (() => string); /** Default "Copy". */ label?: string; iconOnly?: boolean; /** Docs and still frames: the copied state. */ done?: boolean; onCopy?: (text: string) => void; className?: string }
export declare function CopyButton(props: CopyButtonProps): React.ReactElement;
export interface PathTextProps { path: string; line?: number; className?: string }
export declare function PathText(props: PathTextProps): React.ReactElement;

export interface Column<Row = any> { key: string; label: React.ReactNode; kind?: 'id' | 'mono' | 'num' | 'meta'; width?: number | string; grow?: boolean; strong?: boolean; sortable?: boolean; priority?: 'low'; /** Never offered in the column menu. */ locked?: boolean; /** In a two-line table: the cell wraps to two lines and ends in an ellipsis. */ wrap?: boolean; /** Name in the column menu when label is not a string. */ menuLabel?: string; /** The header's tooltip: the whole name, and what the column holds. */ title?: string; /** Out of the table until the columns menu brings it back. */ defaultHidden?: boolean; /** Resize limits in px. Defaults: 56 for kind 'id', else 48; 480. */ minWidth?: number; maxWidth?: number; render?: (row: Row) => React.ReactNode }
export interface RowGroup<Row = any> { id: string; title?: React.ReactNode; count?: number; rows: Row[] }
export type PulseState = 'pulse' | 'peak' | 'trace';
export interface DataTableProps<Row = any> { /** Live changes per row id: 'pulse' plays the pulse (a suffix such as 'pulse#2' restarts it), 'trace' keeps the edge only, 'peak' holds the fill still (documents, still frames). */ pulse?: Record<string, PulseState | string>; /** Rows that no longer match the filter after a change: they stay in place, quieter. */ outOfFilter?: string[]; /** The tooltip of such a row. */ outNote?: (row: Row) => string; /** Draws the hover fill on one row (documents, still frames). */ hoverId?: string | null; columns: Column<Row>[]; rows?: Row[]; groups?: RowGroup<Row>[]; rowKey?: string; selectedId?: string | null; defaultSelectedId?: string; onSelect?: (id: string) => void; onOpen?: (row: Row) => void; sort?: { key: string; dir: 'asc' | 'desc' }; onSort?: (sort: { key: string; dir: 'asc' | 'desc' }) => void; touch?: boolean; /** This pane holds keyboard focus: the selected row is drawn in selection even without DOM focus. */ active?: boolean; /** Fixed table layout: columns are exactly their width, the grow column takes the rest. */ fixed?: boolean; /** 2: every row is 44px, for records whose main column is a sentence. */ lines?: 1 | 2; /** Hide columns in this order while the grow column would be narrower than min px. */ fit?: { order: string[]; min: number }; /** A last header cell with the Columns menu. */ columnMenu?: boolean; columnState?: Record<string, 'show' | 'hide'>; onColumnState?: (state: Record<string, 'show' | 'hide'>) => void; /** Widths the owner dragged, px by column key. */ widths?: Record<string, number>; onWidths?: (widths: Record<string, number>) => void; /** The owner's column order (keys); locked columns at the start keep their place. */ order?: string[] | null; onOrder?: (order: string[] | null) => void; /** Keep widths, order and shown columns in this browser under "aghub.layout.v1.<layoutKey>". */ layoutKey?: string; /** Fixed tables: drag the right edge of a header, double-click it to fit. Default true. */ resizable?: boolean; /** Fixed tables: drag a header to move its column. Default true. */ reorderable?: boolean; /** The name the Open button says: "Open DM-142". */ openLabel?: (row: Row) => string; /** The Open button's tooltip. Default "Open (Enter)". */ openTip?: string; columnsOpen?: boolean; onColumnsOpenChange?: (open: boolean) => void; /** Docs and still frames: a column being resized, a header being moved (before: the column it goes before; dx: the ghost's offset), a column's menu open. */ still?: { resize?: string; move?: string; before?: string; dx?: number; menu?: string }; label: string; empty?: React.ReactNode; className?: string; style?: React.CSSProperties }
export declare function DataTable<Row = any>(props: DataTableProps<Row>): React.ReactElement;

export interface TreeNode { id: string; label: React.ReactNode; /** A second line under the label: counts, a path, small chips. */ sub?: React.ReactNode; icon?: IconName; meta?: React.ReactNode; end?: React.ReactNode; mono?: boolean; /** The label struck through: no longer in force. */ struck?: boolean; children?: TreeNode[] }
export interface TreeProps { nodes: TreeNode[]; expanded?: string[]; defaultExpanded?: string[]; onExpandedChange?: (ids: string[]) => void; selectedId?: string | null; defaultSelectedId?: string; onSelect?: (id: string) => void; onOpen?: (node: TreeNode) => void; /** A right click, Shift F10 or the Menu key on a row: open a ContextMenu at `at` (viewport px). The row is not selected by it. */ onContextMenu?: (node: TreeNode, at: { x: number; y: number }) => void; touch?: boolean; /** Phone lists: top-level branches read as section heads, leaves have no chevron slot. */ flush?: boolean; /** false: no Open button at the end of a leaf that opens. */ openButton?: boolean; openTip?: string; label: string; className?: string }
export declare function Tree(props: TreeProps): React.ReactElement;

export interface InspectorSection { title?: string; rows?: Array<{ label: string; value: React.ReactNode; mono?: boolean }>; content?: React.ReactNode }
export interface InspectorProps { title?: React.ReactNode; id?: string; status?: React.ReactNode; sections?: InspectorSection[]; actions?: React.ReactNode; label?: string; className?: string; children?: React.ReactNode }
export declare function Inspector(props: InspectorProps): React.ReactElement;

export interface MenuItem { id?: string; label?: string; icon?: IconName; kbd?: string; checked?: boolean; /** One of a set that excludes each other: role menuitemradio. */ radio?: boolean; disabled?: boolean; danger?: boolean; separator?: boolean; group?: string }
export interface MenuListProps { items: MenuItem[]; onSelect?: (item: MenuItem) => void; onClose?: () => void; autoFocus?: boolean; defaultActiveId?: string; label?: string; className?: string; style?: React.CSSProperties }
export declare function MenuList(props: MenuListProps): React.ReactElement;
export interface ContextMenuProps { items: MenuItem[]; /** Viewport px. Clamp them yourself. */ x?: number; y?: number; /** Instead of y: px from the bottom edge; the menu grows upward. */ bottom?: number; /** A selector for the trigger: a press on it does not count as outside, so the trigger can toggle the menu. */ ignore?: string; open?: boolean; inline?: boolean; onSelect?: (item: MenuItem) => void; onClose?: () => void; autoFocus?: boolean; defaultActiveId?: string; label?: string; className?: string }
export declare function ContextMenu(props: ContextMenuProps): React.ReactElement | null;
export type ThemeChoice = 'system' | 'light' | 'dark';
export type ThemeName = 'light' | 'dark';
/** The owner's theme choice. "system" is the default and is not stored; it follows prefers-color-scheme (light when the OS asks for light, dark otherwise). */
export interface ThemeApi {
  /** The localStorage key: 'agents-hub.theme'. */ key: string;
  /** System, Light, Dark: for a SegmentedControl or a Select. */ options: { id: ThemeChoice; label: string }[];
  /** The stored choice; 'system' when nothing is stored or storage is blocked. */ stored(): ThemeChoice;
  /** What the OS asks for now. */ system(): ThemeName;
  /** The theme a choice means now. */ resolve(choice?: ThemeChoice | string | null): ThemeName;
  /** Sets data-theme (resolved) and data-theme-choice on <html>, or on `el`. Without a choice: the stored one. Returns the theme. */ apply(choice?: ThemeChoice | string | null, el?: Element | null): ThemeName;
  /** Stores the choice (removes the key for 'system') and applies it. */ set(choice: ThemeChoice | string, el?: Element | null): ThemeName;
  /** Re-applies when the OS setting changes or another tab stores a choice. Returns a function that stops it. */ watch(el?: Element | null, onChange?: (choice: ThemeChoice, theme: ThemeName) => void): () => void;
  /** The "Theme" group for a menu: a group title and three radio items with ids 'theme:system' | 'theme:light' | 'theme:dark'. */ menuItems(choice?: ThemeChoice | string | null): MenuItem[];
}
export declare const theme: ThemeApi;
/** Choice, resolved theme and a setter for a React host; applies to <html> and follows the OS and other tabs. */
export declare function useTheme(): [ThemeChoice, ThemeName, (choice: ThemeChoice | string) => void];
export interface DropdownMenuProps { label: string; items: MenuItem[]; onSelect?: (item: MenuItem) => void; variant?: ButtonProps['variant']; size?: ButtonProps['size']; icon?: IconName; iconOnly?: boolean; align?: 'start' | 'end'; open?: boolean; defaultOpen?: boolean; onOpenChange?: (open: boolean) => void; autoFocus?: boolean; disabled?: boolean; /** A menu of writes this session may not make: the trigger stays, locked, chevron included (see Button locked); the menu never opens. */ locked?: string; onLockedClick?: () => void; className?: string }
export declare function DropdownMenu(props: DropdownMenuProps): React.ReactElement;

export interface DialogProps { title: React.ReactNode; open?: boolean; inline?: boolean; onClose?: () => void; /** Buttons, primary first. */ actions?: React.ReactNode; footerStart?: React.ReactNode; wide?: boolean; width?: number; className?: string; children?: React.ReactNode }
export declare function Dialog(props: DialogProps): React.ReactElement | null;

export interface PaletteItem { id: string; label: string; icon?: IconName; hint?: string; kbd?: string; mono?: boolean }
export interface CommandPaletteProps { groups: Array<{ title?: string; items: PaletteItem[] }>; open?: boolean; inline?: boolean; query?: string; onQuery?: (text: string) => void; activeId?: string | null; onActive?: (id: string) => void; onRun?: (item: PaletteItem) => void; onClose?: () => void; placeholder?: string; empty?: React.ReactNode; footer?: boolean; autoFocus?: boolean; label?: string; className?: string }
export declare function CommandPalette(props: CommandPaletteProps): React.ReactElement | null;

export interface NoticeAction { label: string; onClick?: () => void; /** A write this session may not make: the action stays where it is, looks disabled and says why (see Button locked). */ locked?: string; onLockedClick?: () => void }
export interface ToastProps { tone?: StatusTone; title?: React.ReactNode; icon?: IconName; actions?: NoticeAction[]; onClose?: () => void; className?: string; children?: React.ReactNode }
export declare function Toast(props: ToastProps): React.ReactElement;
export interface BannerProps { tone?: StatusTone; title?: React.ReactNode; icon?: IconName; actions?: NoticeAction[]; onClose?: () => void; /** A condition of the whole window (signed out): stands under the toolbar in div.ah-winbar, rounded. */ window?: boolean; className?: string; children?: React.ReactNode }
export declare function Banner(props: BannerProps): React.ReactElement;

export interface TooltipProps { content: React.ReactNode; kbd?: string; placement?: 'top' | 'bottom'; align?: 'start' | 'end'; /** Force it visible (docs, tours). */ open?: boolean; className?: string; children: React.ReactElement }
export declare function Tooltip(props: TooltipProps): React.ReactElement;

export interface ProgressBarProps { /** 0..1; omit for indeterminate. */ value?: number; label?: React.ReactNode; valueText?: React.ReactNode; 'aria-label'?: string; className?: string }
export declare function ProgressBar(props: ProgressBarProps): React.ReactElement;

export interface SkeletonProps { variant?: 'table' | 'tree' | 'text' | 'block'; rows?: number; width?: number | string; height?: number | string; label?: string; className?: string }
export declare function Skeleton(props: SkeletonProps): React.ReactElement;

export interface EmptyStateProps { icon?: IconName; title?: React.ReactNode; actions?: React.ReactNode; hints?: ShortcutHint[]; className?: string; children?: React.ReactNode }
export declare function EmptyState(props: EmptyStateProps): React.ReactElement;

export type CodeToken = [type: '' | 'keyword' | 'type' | 'string' | 'number' | 'comment' | 'function' | 'property', text: string];
export interface CodeBlockProps { code: string; /** 'json', 'text', 'log', or any C-like language name; 'sql' is case-insensitive for keywords. */ lang?: string; title?: string; startLine?: number; highlight?: number[]; diff?: Record<number, DiffKind>; lineNumbers?: boolean; /** Break long lines instead of scrolling sideways: prose shown as source. */ wrap?: boolean; /** Lines can be picked: a click, or Up / Down in the focused block, reports the line number. */ onLineClick?: (line: number) => void; maxHeight?: number | string; copy?: boolean; onCopy?: (code: string) => void; className?: string }
export declare const CodeBlock: { (props: CodeBlockProps): React.ReactElement; tokenize(code: string, lang: string): CodeToken[][] };

export interface DiagramNodeProps { title: React.ReactNode; subtitle?: React.ReactNode; mono?: boolean; icon?: IconName; category?: VizSlot; state?: BuildState; selected?: boolean; dimmed?: boolean; diff?: DiffKind; x?: number; y?: number; width?: number; tooltip?: string; end?: React.ReactNode; /** The node the picture is built around: a neutral 2px outline. Not the selection. */ current?: boolean; /** A pile of several nodes: a second edge behind the box. */ stack?: boolean; /** warning: amber border and subtitle, a stale fact under a freshness overlay. */ tone?: 'warning'; /** middle: a file name keeps its last 10 characters. Default end. */ clip?: 'end' | 'middle'; /** An overlay value as a 4px bar on the left edge, heat-1 to heat-5. Write the number as `end`. */ heat?: 1 | 2 | 3 | 4 | 5; /** One word in the tag style: "planned". After the subtitle on a two-line node, at the end of a one-line node. */ tag?: React.ReactNode; /** The title struck through: no longer in force (a superseded decision). */ struck?: boolean; /** The title in the mono font: a path, a table, a method. */ code?: boolean; /** Phone: 44px tall, the smallest tap target. */ touch?: boolean; /** Said with the name to screen readers, after the state: "source changed, check", "superseded by D30". */ flags?: string[]; /** Set by Diagram: data-node. */ id?: string; /** Set by Diagram when the diagram opens nodes: the Open glyph at the end, one click on it opens. */ open?: () => void; openTip?: string; as?: 'button' | 'div'; onClick?: () => void; className?: string }
export declare function DiagramNode(props: DiagramNodeProps): React.ReactElement;
export interface DiagramGroupProps { title: React.ReactNode; icon?: IconName; count?: number | string; /** px: the title is cut at the end to this width; the count is never cut; the full title is the tooltip. */ titleWidth?: number; state?: BuildState; dimmed?: boolean; x?: number; y?: number; width?: number; height?: number; className?: string; children?: React.ReactNode }
export declare function DiagramGroup(props: DiagramGroupProps): React.ReactElement;
export interface EdgeLabelProps { /** Center point, for absolute placement. */ x?: number; y?: number; mono?: boolean; icon?: IconName; /** The sign +, - or ~ before the text. */ diff?: DiffKind; selected?: boolean; dimmed?: boolean; className?: string; children?: React.ReactNode }
export declare function EdgeLabel(props: EdgeLabelProps): React.ReactElement;
export interface DiagramNodeSpec extends DiagramNodeProps { id: string; x: number; y: number; height?: number; /** Draw this node as an EntityTable (a table with its columns); title is its name. Selection, dimming, focus and keys are the node's. */ entity?: Omit<EntityTableProps, 'name' | 'x' | 'y' | 'selected' | 'dimmed' | 'onClick'> }
export interface DiagramGroupSpec extends DiagramGroupProps { id: string }
export interface DiagramEdge { id?: string; from: string; to: string; label?: React.ReactNode; /** 12px icon before the label: where the edge came from. */ icon?: IconName; /** Route the edge yourself: an orthogonal polyline in canvas pixels. The head follows the last run. */ points?: Array<[number, number]>; /** Centre of the label on a routed edge; default the middle of the longest run. */ labelAt?: [number, number]; /** Drawn in the diff color, the sign before the label. */ diff?: DiffKind; /** false: no arrowhead, for a run that shares its head with another. */ head?: boolean; mono?: boolean; state?: BuildState; category?: VizSlot; selected?: boolean; dimmed?: boolean }
export interface DiagramProps { width: number; height: number; nodes: DiagramNodeSpec[]; groups?: DiagramGroupSpec[]; edges?: DiagramEdge[]; selectedId?: string | null; defaultSelectedId?: string; onSelect?: (id: string | null) => void; /** First click selects, a click on the selected node or Enter calls this. */ onOpen?: (id: string) => void; /** One tab stop; arrows move the selection to the nearest node in that direction. */ nav?: boolean; /** The tooltip of the Open glyph on a node: "Focus on it (Enter)". */ openTip?: string; /** Dim everything that is not the selection or its neighbors. Default true. */ focusSelection?: boolean; grid?: boolean; label?: string; className?: string; style?: React.CSSProperties; children?: React.ReactNode }
export declare function Diagram(props: DiagramProps): React.ReactElement;

export type LegendItem =
  | { kind?: 'swatch'; viz: VizSlot; label: React.ReactNode }
  | { kind: 'line'; state?: 'planned' | 'selected' | 'dimmed'; viz?: VizSlot; /** An arrowhead at the end: a line that has one on the canvas. */ arrow?: boolean; label: React.ReactNode }
  | { kind: 'box'; state?: 'planned' | 'hover' | 'selected' | 'dimmed'; label: React.ReactNode }
  | { kind: 'heat'; label: React.ReactNode }
  | { kind: 'icon'; icon: IconName; /** A CSS color (a token) when the mark it explains is colored. */ color?: string; label: React.ReactNode };
export interface LegendProps { title?: React.ReactNode; items: LegendItem[]; row?: boolean; label?: string; className?: string }
export declare function Legend(props: LegendProps): React.ReactElement;

export interface MinimapProps { world: { width: number; height: number }; viewport?: { x: number; y: number; width: number; height: number }; nodes?: Array<{ id?: string; x: number; y: number; width?: number; height?: number; selected?: boolean }>; onMove?: (pos: { x: number; y: number }) => void; width?: number; label?: string; className?: string }
export declare function Minimap(props: MinimapProps): React.ReactElement;

export interface ZoomLevel { id: string; label: string; title?: string }
export interface ZoomControlsProps { /** 1 = 100% */ zoom?: number; onZoom?: (zoom: number) => void; min?: number; max?: number; step?: number; onFit?: () => void; /** Semantic zoom: named levels of detail instead of percentages. */ levels?: ZoomLevel[]; level?: string; onLevel?: (id: string) => void; column?: boolean; label?: string; className?: string }
export declare function ZoomControls(props: ZoomControlsProps): React.ReactElement;

export interface MatrixCellProps { value?: React.ReactNode; heat?: HeatStep; empty?: boolean; icon?: IconName; /** A cell that needs attention: warning (a version conflict), error (a cycle). Always with an icon. */ tone?: 'warning' | 'error'; /** planned: a dashed outline without fill. */ state?: BuildState; diff?: DiffKind; selected?: boolean; dimmed?: boolean; label?: string; title?: string; onClick?: () => void; className?: string }
export interface MatrixHeader { label: React.ReactNode; title?: string; /** A second, quieter text in mono: a version. */ note?: React.ReactNode; /** A node after the label: a marker. */ end?: React.ReactNode; tone?: 'warning' | 'error'; planned?: boolean }
export interface MatrixCellSpec extends MatrixCellProps { /** The cell takes no click (the diagonal). */ inert?: boolean }
export declare function MatrixCell(props: MatrixCellProps): React.ReactElement;
export interface MatrixProps { rows: Array<string | MatrixHeader>; cols: Array<string | MatrixHeader>; cell?: (row: string | MatrixHeader, col: string | MatrixHeader, rowIndex: number, colIndex: number) => MatrixCellSpec | null; /** A cell, or a whole row or column when only one of the two is given. */ selected?: { row?: number; col?: number } | null; onCellClick?: (rowIndex: number, colIndex: number) => void; onRowClick?: (rowIndex: number) => void; onColClick?: (colIndex: number) => void; /** Headers stay at the top and the left of the nearest scrolling box. */ sticky?: boolean; /** vertical: names read bottom to top in 28px columns, for a wide matrix. */ colHeaders?: 'horizontal' | 'vertical'; /** The top left cell: how to read the matrix. */ corner?: React.ReactNode; /** Phone: 44px rows, a row header is the tap target. */ touch?: boolean; label: string; className?: string }
export declare function Matrix(props: MatrixProps): React.ReactElement;

export interface SequenceActor { id: string; label: string; subtitle?: string; icon?: IconName; category?: VizSlot; state?: BuildState; dimmed?: boolean; tooltip?: string; /** false: a planned actor without the "planned" tag. */ tag?: boolean }
export interface SequenceMessage { id?: string; /** from equal to to: a step inside one actor, drawn to the right of its lifeline. */ from: string; to: string; label: string; kind?: 'call' | 'reply'; state?: BuildState; mono?: boolean; tooltip?: string; selected?: boolean; dimmed?: boolean }
export interface SequenceSection { /** A title row across all columns. Drawn only together with its first step. */ section: string; note?: string }
export interface SequenceDiagramProps { actors: SequenceActor[]; messages: Array<SequenceMessage | SequenceSection>; /** Draw the first N steps and say "showing N of M steps". */ limit?: number; /** How many the "Show more" button adds; default the limit. */ step?: number; onMore?: () => void; selectedId?: string | null; /** Makes every step a button. */ onSelect?: (id: string) => void; /** Dim the steps that are not selected. */ dimOthers?: boolean; label?: string; className?: string }
export declare function SequenceDiagram(props: SequenceDiagramProps): React.ReactElement;

export interface EntityColumn { name: string; type: string; key?: 'pk' | 'fk'; diff?: DiffKind; title?: string; /** A key into its own table: "self" after the type, no line. */ self?: boolean; /** Never hidden by maxRows, like a key column: a soft reference that a line starts from. */ keep?: boolean }
export interface EntityTableProps { name: string; columns: EntityColumn[]; count?: number | string; icon?: IconName; state?: BuildState; /** One word in the header: "planned". */ tag?: React.ReactNode; /** A node after the name: a check icon, a diff mark. */ end?: React.ReactNode; tooltip?: string; /** Inside a Diagram: data-entity. */ id?: string; selected?: boolean; dimmed?: boolean; x?: number; y?: number; width?: number; /** At most this many rows of columns: the last one says "+N more columns". Key columns and keep columns are always shown; the hidden ones are the last plain columns. */ maxRows?: number; /** Said with the name to screen readers. */ flags?: string[]; tabIndex?: number; onKeyDown?: (e: React.KeyboardEvent) => void; /** Makes the table a tab stop; Enter and Space act. */ onClick?: () => void; className?: string }
export declare const EntityTable: ((props: EntityTableProps) => React.ReactElement) & {
  /** The rows a table shows under maxRows, in their order, and the columns it hides: a diagram starts a line at the row of its column. */
  visibleColumns(columns: EntityColumn[], maxRows?: number): { shown: EntityColumn[]; hidden: EntityColumn[] };
};

export interface BottomSheetProps { title: React.ReactNode; open?: boolean; inline?: boolean; onClose?: () => void; actions?: React.ReactNode; label?: string; className?: string; children?: React.ReactNode }
export declare function BottomSheet(props: BottomSheetProps): React.ReactElement | null;

export interface BottomTabItem { id: string; icon: IconName; label: string; badge?: boolean | number }
export interface BottomTabBarProps { items: BottomTabItem[]; active?: string; onSelect?: (id: string) => void; fixed?: boolean; label?: string; className?: string }
export declare function BottomTabBar(props: BottomTabBarProps): React.ReactElement;

export interface ProseProps { /** A small Markdown subset: paragraphs, - and 1. lists, ## headings, > quotes, `code`, **bold**, [[card links]]. */ text?: string; /** Only the inline marks, in a span: for a table cell or a row title. */ inline?: boolean; className?: string; children?: React.ReactNode }
export declare function Prose(props: ProseProps): React.ReactElement;

export interface ProvenanceProps { /** Author: "owner", "main session", a subagent or worker name. */ who?: string; icon?: IconName; /** Short session id: "s:4d5e6f70" */ session?: string; sessionState?: SessionChipProps['state']; account?: string; model?: string; tokens?: number | string; /** "06.10.2026 08:14" */ at?: string; className?: string }
export declare function Provenance(props: ProvenanceProps): React.ReactElement;
export interface NoteProps extends ProvenanceProps { /** Markdown subset, as in Prose. */ text?: string; /** Marks the note as a question waiting for the owner. */ question?: boolean; children?: React.ReactNode }
export declare function Note(props: NoteProps): React.ReactElement;

export interface FieldChange { field: string; from?: React.ReactNode; to?: React.ReactNode; note?: React.ReactNode; /** A collapsed text diff: the lines, and which line numbers were added, removed or changed. */ diff?: { code: string; marks: Record<number, DiffKind> } }
export interface HistoryEntryProps extends Omit<ProvenanceProps, 'at'> { /** "06.10.2026 08:15:42" */ at: string; changes: FieldChange[]; /** The newest version. */ current?: boolean; /** The card is showing this version. */ selected?: boolean; onViewAsOf?: () => void }
export declare function HistoryEntry(props: HistoryEntryProps): React.ReactElement;

export interface LinkItem { /** Omit for a row without an arrow. */ direction?: 'out' | 'in'; /** The other record's id, or a file name. */ code: string; project?: ProjectSlot; /** For a row that is not a task: this icon and the code in mono replace the project badge. */ icon?: IconName; title: string; status?: TaskStatusValue; until?: string; work?: boolean; /** Replaces the status chip. */ end?: React.ReactNode; /** The record being viewed. */ current?: boolean; [key: string]: unknown }
export interface LinkGroup { /** The link type: "blocks", "discovered-from", or a custom string. */ type: string; /** One of the types that affect readiness. */ readiness?: boolean; /** What the head says instead of the number of rows: "6 of 15". */ count?: React.ReactNode; links: LinkItem[] }
export interface LinkListProps { groups: LinkGroup[]; onOpen?: (link: LinkItem) => void; /** false: no group heads. */ heads?: boolean; empty?: React.ReactNode; className?: string }
export declare function LinkList(props: LinkListProps): React.ReactElement;

export interface FieldSlotProps { title: string; count?: number | string; /** A short remark after the title: "append-only". */ note?: React.ReactNode; /** As-of view: the field has changed since the moment shown. */ changed?: boolean; readOnly?: boolean; /** The Edit button stays, locked, with this reason (a read-only session); readOnly removes it instead (an as-of view). */ locked?: string; onLockedClick?: () => void; editing?: boolean; onEdit?: () => void; editKbd?: string; onSave?: () => void; onCancel?: () => void; saveLabel?: string; /** One line next to Save and Cancel while editing: what Save does now (an InlineStatus). */ footNote?: React.ReactNode; /** The editor; or a child marked data-slot="editor". A child marked data-slot="notice" shows above it while editing, data-slot="actions" in the header. */ editor?: React.ReactNode; className?: string; children?: React.ReactNode }
export declare function FieldSlot(props: FieldSlotProps): React.ReactElement;

export type ConflictChoice = 'mine' | 'theirs' | 'merge';
export interface ConflictFieldProps { field: string; note?: React.ReactNode; /** Two strings for a text field (line marks, Merge text), or two nodes for a value. */ mine: React.ReactNode; theirs: React.ReactNode; mineBy?: ProvenanceProps; theirsBy?: ProvenanceProps; choice?: ConflictChoice; defaultChoice?: ConflictChoice; onChoice?: (choice: ConflictChoice) => void; /** Text fields only. Default true. */ mergeable?: boolean; /** Start of the merged text; mine by default. */ merged?: string; onMerged?: (text: string) => void; /** Names of the two sides and of the choices. */ labels?: { mine?: string; theirs?: string; keepMine?: string; takeTheirs?: string; merge?: string; kept?: string }; rows?: number; /** false shows both texts in full. */ maxHeight?: number | string | false; /** One side cannot be chosen: the other choice is disabled, Merge is not offered. */ only?: 'mine' | 'theirs'; /** Tooltip of the disabled choice. */ onlyWhy?: string; className?: string }
export declare function ConflictField(props: ConflictFieldProps): React.ReactElement;
export interface ViewCardProps { id?: string; title: string; icon?: IconName; /** The question the view answers; two lines at most. */ question?: React.ReactNode; /** "530 nodes · 720 edges" */ counts?: React.ReactNode; /** DD.MM.YYYY HH:mm */ generated?: string; /** A source changed after the view was generated: the reason, shown as the tooltip of a "check" chip. */ stale?: string | boolean; /** The jump keys: "G L". */ kbd?: string; selected?: boolean; /** false: selected, but keyboard focus is in another pane. */ active?: boolean; /** First click. */ onSelect?: () => void; /** Click on the selected card. */ onOpen?: () => void; tooltip?: string; tabIndex?: number; className?: string; /** One extra line: project badges. */ children?: React.ReactNode }
export declare function ViewCard(props: ViewCardProps): React.ReactElement;

export interface BoardCardSpec { id: string; /** Shown id; defaults to id. */ code?: string; project?: ProjectSlot; work?: boolean; title: string; priority?: 0 | 1 | 2 | 3 | 4; /** The task waits for the owner's answer. */ waiting?: boolean; /** Blocker ids as text: "DM-139, DM-142" */ blockedBy?: string; /** The column it moved to: a dashed placeholder. */ moved?: string; /** It stopped matching the query: kept in place, dimmed. */ left?: boolean; pulse?: string; unconfirmed?: boolean }
export interface BoardCardProps extends BoardCardSpec { /** Live change: 'pulse', 'trace', or 'peak' (still frames). */ pulse?: PulseState | string; /** The place this card left: its height, dashed, "moved to <column>". */ moved?: string; /** The project is unconfirmed: a hollow square. */ unconfirmed?: boolean; /** The task stopped matching the query; the card stays in place, dimmed, until the next refresh. Not one of the column's total. */ left?: boolean; selected?: boolean; /** False when another pane owns the selection. */ active?: boolean; dragging?: boolean; /** The copy under the pointer. */ ghost?: boolean; onSelect?: () => void; /** Also draws the Open button at the end of the first line. */ onOpen?: () => void; openTip?: string; tabIndex?: number; className?: string; style?: React.CSSProperties }
export declare function BoardCard(props: BoardCardProps): React.ReactElement;
export interface BoardColumnSpec { id: string; /** The column is a task status: the head shows its chip. */ status?: TaskStatusValue; title?: React.ReactNode; cards: BoardCardSpec[]; /** All tasks of the column, when more exist than the cards loaded. */ total?: number; /** WIP limit; shown only when above 0. */ wip?: number; collapsed?: boolean }
export interface BoardProps { columns: BoardColumnSpec[]; selectedId?: string | null; onSelect?: (id: string) => void; onOpen?: (id: string) => void; active?: boolean; /** true, or the reason the drop is refused, as a sentence. */ canDrop?: (card: BoardCardSpec, toColumnId: string, fromColumnId: string) => true | string; onMove?: (card: BoardCardSpec, toColumnId: string, fromColumnId: string) => void; onCollapse?: (columnId: string, collapsed: boolean) => void; onMore?: (columnId: string) => void; /** Force the drag state (docs, still frames). */ drag?: { id: string; over: string } | null; /** A note the screen keeps under a card (one or two InlineStatus lines); never under a moved placeholder. */ noteFor?: (cardId: string) => React.ReactNode; /** Column widths the owner dragged (190 to 480 px); a column without one shares the rest. */ widths?: Record<string, number>; onWidths?: (widths: Record<string, number>) => void; resizable?: boolean; /** Docs and still frames: the column whose edge is being dragged. */ resizing?: string; label?: string; className?: string }
export declare function Board(props: BoardProps): React.ReactElement;

export interface WorkMarkerProps { className?: string }
export declare function WorkMarker(props: WorkMarkerProps): React.ReactElement;
export interface ProjectBadgeProps { /** Created by an agent and not confirmed yet: no colour slot, a hollow square, and "unconfirmed" where the name is shown. */ unconfirmed?: boolean; /** Who created it, for the tooltip of an unconfirmed project. */ by?: string; color?: ProjectSlot; /** The key: "DM" */ code?: string; name?: string; /** With code and name: show the key only, the name goes to the tooltip. */ short?: boolean; /** Appends the Work marker. */ work?: boolean; className?: string }
export declare function ProjectBadge(props: ProjectBadgeProps): React.ReactElement;

export interface SegmentOption { id: string; label?: string; icon?: IconName; /** Tooltip; the accessible name of an icon-only segment. */ title?: string; count?: number | string; disabled?: boolean }
export interface SegmentedControlProps { options: Array<string | SegmentOption>; value?: string; defaultValue?: string; onChange?: (id: string) => void; size?: 'md' | 'touch'; block?: boolean; label: string; className?: string }
export declare function SegmentedControl(props: SegmentedControlProps): React.ReactElement;

export interface InboxCardProps { /** Task id: "DM-142" */ code: string; project: ProjectSlot; work?: boolean; priority?: 0 | 1 | 2 | 3 | 4; /** When it was asked: "06.10.2026 08:15" */ since?: string; title: string; /** The agent's question. */ question?: string; askedBy?: string; askedIcon?: IconName; session?: string; sessionState?: SessionChipProps['state']; selected?: boolean; /** The selection came from this panel: draw it in selection, as the focused pane. */ active?: boolean; onSelect?: () => void; /** A click on the selected card. */ onOpen?: () => void; onAnswer?: () => void; answerLabel?: string; answerKbd?: string; /** The Answer button stays, locked, with this reason. */ answerLocked?: string; onLockedClick?: () => void; className?: string }
export declare function InboxCard(props: InboxCardProps): React.ReactElement;

export interface GateProps { /** The one line under the product name: what the page does. */ title: React.ReactNode; /** The address the page is open on, in mono: "localhost:5180". */ host?: string; /** Default "Agents Hub". */ product?: string; /** A Banner across the top of the island: a condition that blocks the page. */ banner?: React.ReactNode; /** A quiet line under a rule: the recovery path. */ footer?: React.ReactNode; /** Island width in px, default 400. */ width?: number; className?: string; children?: React.ReactNode }
export declare function Gate(props: GateProps): React.ReactElement;

export interface InlineStatusProps { tone?: Tone; /** The step waits on something outside the page (Windows Hello): the spinner glyph and aria-busy. */ busy?: boolean; icon?: IconName | false; /** Point the control's aria-describedby here. */ id?: string; className?: string; children?: React.ReactNode }
export declare function InlineStatus(props: InlineStatusProps): React.ReactElement;

export interface PopoverTrigger { onClick: () => void; 'aria-haspopup': 'dialog'; 'aria-expanded': boolean; 'aria-controls'?: string; open: boolean }
export interface FilterOption { id: string; label: string; /** What the option shows instead of its label: a TaskStatus chip, a Priority mark. */ node?: React.ReactNode }
export interface FilterField { id: string; label: string; icon?: IconName; /** multi: checkboxes; one: one choice; text: a field. */ kind: 'multi' | 'one' | 'text'; options?: FilterOption[]; /** multi: ids; one: an id; text: the text. Empty: no chip. */ value?: string[] | string | null; placeholder?: string }
export interface FilterBarProps { /** In the order of the picker; a field with a value is a chip, in the same order. */ fields: FilterField[]; onChange?: (fieldId: string, value: string[] | string | null) => void; open?: boolean; onOpenChange?: (open: boolean) => void; /** The field open in the picker; null: the list of fields. */ field?: string | null; onFieldChange?: (fieldId: string | null) => void; /** The panel's left edge in px from the bar; by default it stands under the chip or button that opened it. */ at?: number; /** Docs and still frames: the open panel does not take the focus. */ still?: boolean; /** No room: the chips fold into one chip "Filters: 3" that opens the list of fields with their values. */ collapsed?: boolean; triggerLabel?: string; label?: string; className?: string }
export declare function FilterBar(props: FilterBarProps): React.ReactElement;

export interface PopoverProps { /** Returns the trigger button; spread the attributes on it. */ trigger: (t: PopoverTrigger) => React.ReactElement; title?: React.ReactNode; icon?: IconName; open?: boolean; defaultOpen?: boolean; onOpenChange?: (open: boolean) => void; /** end: the panel lines up with the trigger's right edge. */ align?: 'start' | 'end'; /** px, default 280, at most 360. */ width?: number; /** false: focus stays on the trigger when it opens. */ autoFocus?: boolean; label?: string; className?: string; children?: React.ReactNode }
export declare function Popover(props: PopoverProps): React.ReactElement;

export interface ModeItemProps { icon: IconName; /** "Eco until 00:00" */ label: string; /** The popover title: "Eco mode". */ title?: string; /** The tooltip: "Eco ends at 00:00, in 13 h 48 min". */ countdown?: string; /** Default info. */ tone?: StatusTone; open?: boolean; defaultOpen?: boolean; onOpenChange?: (open: boolean) => void; /** Force the tooltip visible (docs). */ tooltipOpen?: boolean; align?: 'start' | 'end'; /** Popover width, default 300. */ width?: number; /** The popover body. */ children?: React.ReactNode }
export declare function ModeItem(props: ModeItemProps): React.ReactElement;

export interface DiffHunkProps { /** Where it is: "lines 10-13". */ range: string; added?: number; removed?: number; /** The terms of the fact this hunk names, shown as tags; `open` is the caller's. */ terms?: string[]; /** Said instead of the tags when there are none. Default "no term of the fact". */ none?: string; open?: boolean; onToggle?: () => void; code: string; lang?: string; /** Diff marks by line, 1-based: { 3: 'removed', 4: 'added' }. */ marks?: Record<number, 'added' | 'removed' | 'changed'>; /** Default true. */ wrap?: boolean; className?: string }
export declare function DiffHunk(props: DiffHunkProps): React.ReactElement;

declare global {
  interface Window {
    AgentsHub: {
      theme: typeof theme; useTheme: typeof useTheme; Gate: typeof Gate; InlineStatus: typeof InlineStatus; Popover: typeof Popover; FilterBar: typeof FilterBar; PaneHandle: typeof PaneHandle; TooltipLayer: typeof TooltipLayer; OpenButton: typeof OpenButton; CopyButton: typeof CopyButton; PathText: typeof PathText; ModeItem: typeof ModeItem; DiffHunk: typeof DiffHunk;
      ToolStripe: typeof ToolStripe; ToolWindow: typeof ToolWindow; TabBar: typeof TabBar; StatusBar: typeof StatusBar; Breadcrumb: typeof Breadcrumb; SplitPane: typeof SplitPane;
      DataTable: typeof DataTable; Tree: typeof Tree; Inspector: typeof Inspector; Chip: typeof Chip; Badge: typeof Badge; TaskStatus: typeof TaskStatus; Priority: typeof Priority; Freshness: typeof Freshness;
      SessionChip: typeof SessionChip; Button: typeof Button; DropdownMenu: typeof DropdownMenu; ContextMenu: typeof ContextMenu; MenuList: typeof MenuList; Input: typeof Input; Select: typeof Select;
      Checkbox: typeof Checkbox; Radio: typeof Radio; Dialog: typeof Dialog; CommandPalette: typeof CommandPalette; Toast: typeof Toast; Banner: typeof Banner; Tooltip: typeof Tooltip; ProgressBar: typeof ProgressBar;
      Skeleton: typeof Skeleton; EmptyState: typeof EmptyState; ShortcutHints: typeof ShortcutHints; Kbd: typeof Kbd; CodeBlock: typeof CodeBlock; Diagram: typeof Diagram; DiagramNode: typeof DiagramNode;
      DiagramGroup: typeof DiagramGroup; EdgeLabel: typeof EdgeLabel; Legend: typeof Legend; Minimap: typeof Minimap; ZoomControls: typeof ZoomControls; Matrix: typeof Matrix; MatrixCell: typeof MatrixCell;
      SequenceDiagram: typeof SequenceDiagram; EntityTable: typeof EntityTable; BottomSheet: typeof BottomSheet; BottomTabBar: typeof BottomTabBar; Icon: typeof Icon;
      SegmentedControl: typeof SegmentedControl; ProjectBadge: typeof ProjectBadge; WorkMarker: typeof WorkMarker; InboxCard: typeof InboxCard;
      ConflictField: typeof ConflictField; Board: typeof Board; BoardCard: typeof BoardCard; Textarea: typeof Textarea; Prose: typeof Prose; Provenance: typeof Provenance; Note: typeof Note; HistoryEntry: typeof HistoryEntry; LinkList: typeof LinkList; FieldSlot: typeof FieldSlot;
    };
  }
}
