import { HugeiconsIcon } from '@hugeicons/react';
import {
  ArrowDownAZIcon,
  ArrowDownIcon,
  ArrowUpIcon,
  BoxesIcon,
  BracesIcon,
  BugIcon,
  CheckCheckIcon,
  CheckmarkCircle02Icon,
  ChevronDownIcon,
  ChevronRightIcon,
  Columns3 as Columns3Icon,
  CopyIcon,
  CopyXIcon,
  DatabaseIcon,
  Delete02Icon,
  EyeIcon,
  FileInputIcon,
  FileSpreadsheetIcon,
  FileTextIcon,
  InformationCircleIcon,
  FilterIcon,
  FolderOpenIcon,
  GitBranchIcon,
  GlobeIcon,
  GridViewIcon,
  KeyRoundIcon,
  ListFilterIcon,
  ListOrderedIcon,
  Loading03Icon,
  MagnetIcon,
  Maximize01Icon,
  MinusIcon,
  MoonIcon,
  PanelBottomIcon,
  PencilIcon,
  PlayIcon,
  PlusIcon,
  Redo02Icon,
  RefreshCwIcon,
  Rows3Icon,
  SaveIcon,
  SearchIcon,
  ServerIcon,
  SettingsIcon,
  ShieldCheckIcon,
  SquareIcon,
  SunMediumIcon,
  TerminalIcon,
  Undo02Icon,
  WorkflowIcon,
  XIcon,
} from '@hugeicons/core-free-icons';
import type { ComponentProps } from 'react';

type IconProps = Omit<ComponentProps<typeof HugeiconsIcon>, 'icon'>;

function createIcon(icon: ComponentProps<typeof HugeiconsIcon>['icon']) {
  return function Icon(props: IconProps) {
    return <HugeiconsIcon icon={icon} aria-hidden="true" strokeWidth={2} {...props} />;
  };
}

export const ArrowDown = createIcon(ArrowDownIcon);
export const ArrowDownAZ = createIcon(ArrowDownAZIcon);
export const ArrowUp = createIcon(ArrowUpIcon);
export const Boxes = createIcon(BoxesIcon);
export const Braces = createIcon(BracesIcon);
export const Bug = createIcon(BugIcon);
export const CheckCheck = createIcon(CheckCheckIcon);
export const CheckCircle2 = createIcon(CheckmarkCircle02Icon);
export const ChevronDown = createIcon(ChevronDownIcon);
export const ChevronRight = createIcon(ChevronRightIcon);
export const Columns3 = createIcon(Columns3Icon);
export const Copy = createIcon(CopyIcon);
export const CopyX = createIcon(CopyXIcon);
export const Database = createIcon(DatabaseIcon);
export const Eye = createIcon(EyeIcon);
export const FileInput = createIcon(FileInputIcon);
export const FileJson = createIcon(BracesIcon);
export const FileSpreadsheet = createIcon(FileSpreadsheetIcon);
export const FileText = createIcon(FileTextIcon);
export const Info = createIcon(InformationCircleIcon);
export const Filter = createIcon(FilterIcon);
export const FolderOpen = createIcon(FolderOpenIcon);
export const GitBranch = createIcon(GitBranchIcon);
export const Globe = createIcon(GlobeIcon);
export const GridView = createIcon(GridViewIcon);
export const KeyRound = createIcon(KeyRoundIcon);
export const ListFilter = createIcon(ListFilterIcon);
export const ListOrdered = createIcon(ListOrderedIcon);
export const LoaderCircle = createIcon(Loading03Icon);
export const Magnet = createIcon(MagnetIcon);
export const Maximize2 = createIcon(Maximize01Icon);
export const Minus = createIcon(MinusIcon);
export const Moon = createIcon(MoonIcon);
export const PanelBottom = createIcon(PanelBottomIcon);
export const Pencil = createIcon(PencilIcon);
export const Play = createIcon(PlayIcon);
export const Plus = createIcon(PlusIcon);
export const Redo2 = createIcon(Redo02Icon);
export const RefreshCw = createIcon(RefreshCwIcon);
export const Rows3 = createIcon(Rows3Icon);
export const Save = createIcon(SaveIcon);
export const Search = createIcon(SearchIcon);
export const Server = createIcon(ServerIcon);
export const Settings = createIcon(SettingsIcon);
export const ShieldCheck = createIcon(ShieldCheckIcon);
export const Square = createIcon(SquareIcon);
export const SunMedium = createIcon(SunMediumIcon);
export const Terminal = createIcon(TerminalIcon);
export const Trash2 = createIcon(Delete02Icon);
export const Undo2 = createIcon(Undo02Icon);
export const Workflow = createIcon(WorkflowIcon);
export const X = createIcon(XIcon);
