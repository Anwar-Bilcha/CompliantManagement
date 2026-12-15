import {
  Archive, Bell, Building, ChartColumn, Circle, CircleCheck, CircleX, ClipboardCheck, FileText, Gavel, Hourglass, Inbox, KeyRound,
  LayoutDashboard, LoaderCircle, Mail, Plug, Scale, Send, Search, Settings, Share2, ShieldCheck, Users, Landmark, type LucideIcon, type LucideProps,
} from 'lucide-react';

/**
 * Maps configuration icon names (kebab-case lucide names used in tenant configuration and the API
 * contract) to bundled icon components. Unknown names fall back to a neutral circle.
 */
const ICONS: Record<string, LucideIcon> = {
  'layout-dashboard': LayoutDashboard,
  inbox: Inbox,
  'file-text': FileText,
  'bar-chart-3': ChartColumn,
  'chart-column': ChartColumn,
  users: Users,
  settings: Settings,
  mail: Mail,
  'shield-check': ShieldCheck,
  'building-2': Building,
  building: Building,
  landmark: Landmark,
  bell: Bell,
  'clipboard-check': ClipboardCheck,
  loader: LoaderCircle,
  hourglass: Hourglass,
  search: Search,
  gavel: Gavel,
  scale: Scale,
  'check-circle': CircleCheck,
  'circle-check': CircleCheck,
  'x-circle': CircleX,
  'circle-x': CircleX,
  share: Share2,
  'key-round': KeyRound,
  plug: Plug,
  send: Send,
  archive: Archive,
};

export function Icon({ iconName, ...props }: { iconName: string | null | undefined } & Omit<LucideProps, 'name'>) {
  const Component = (iconName && ICONS[iconName]) || Circle;
  return <Component aria-hidden="true" {...props} />;
}
