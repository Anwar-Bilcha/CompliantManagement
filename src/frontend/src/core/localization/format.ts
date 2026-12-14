import { useMemo } from 'react';
import { useLocale } from './LocaleProvider';

export interface Formatters {
  date: (value: string | Date | null | undefined) => string;
  dateTime: (value: string | Date | null | undefined) => string;
  time: (value: string | Date | null | undefined) => string;
  number: (value: number | null | undefined, options?: Intl.NumberFormatOptions) => string;
  percent: (value: number | null | undefined) => string;
  fileSize: (bytes: number) => string;
  /** ISO date (YYYY-MM-DD) of "today" in the tenant time zone — used for date validation. */
  todayIso: () => string;
}

function safeFormatter(locale: string, options: Intl.DateTimeFormatOptions, calendar: string): Intl.DateTimeFormat {
  const candidates = [calendar === 'ethiopic' ? `${locale}-u-ca-ethiopic` : locale, locale, 'en'];
  for (const candidate of candidates) {
    try {
      return new Intl.DateTimeFormat(candidate, options);
    } catch {
      /* try next */
    }
  }
  return new Intl.DateTimeFormat('en', options);
}

function toDate(value: string | Date): Date | null {
  if (value instanceof Date) return value;
  // Date-only values must not be shifted by time zones.
  const d = /^\d{4}-\d{2}-\d{2}$/.test(value) ? new Date(`${value}T12:00:00Z`) : new Date(value);
  return Number.isNaN(d.getTime()) ? null : d;
}

export function createFormatters(locale: string, timeZone: string, calendar: string): Formatters {
  const tz = (() => {
    try {
      new Intl.DateTimeFormat('en', { timeZone });
      return timeZone;
    } catch {
      return undefined;
    }
  })();
  const dateFmt = safeFormatter(locale, { dateStyle: 'medium', timeZone: tz }, calendar);
  const dateTimeFmt = safeFormatter(locale, { dateStyle: 'medium', timeStyle: 'short', timeZone: tz }, calendar);
  const timeFmt = safeFormatter(locale, { timeStyle: 'short', timeZone: tz }, calendar);
  let numberLocale = locale;
  try {
    new Intl.NumberFormat(locale);
  } catch {
    numberLocale = 'en';
  }
  const isoFmt = new Intl.DateTimeFormat('en-CA', { year: 'numeric', month: '2-digit', day: '2-digit', timeZone: tz });

  const fmt = (f: Intl.DateTimeFormat) => (value: string | Date | null | undefined) => {
    if (!value) return '';
    const d = toDate(value);
    return d ? f.format(d) : String(value);
  };

  return {
    date: fmt(dateFmt),
    dateTime: fmt(dateTimeFmt),
    time: fmt(timeFmt),
    number: (value, options) => (value === null || value === undefined ? '' : new Intl.NumberFormat(numberLocale, options).format(value)),
    percent: (value) => (value === null || value === undefined ? '' : new Intl.NumberFormat(numberLocale, { style: 'percent', maximumFractionDigits: 1 }).format(value > 1 ? value / 100 : value)),
    fileSize: (bytes) => {
      const n = new Intl.NumberFormat(numberLocale, { maximumFractionDigits: 1 });
      if (bytes < 1024) return `${n.format(bytes)} B`;
      if (bytes < 1024 * 1024) return `${n.format(bytes / 1024)} KB`;
      return `${n.format(bytes / (1024 * 1024))} MB`;
    },
    todayIso: () => isoFmt.format(new Date()),
  };
}

export function useFormatters(): Formatters {
  const { locale, timezone, calendar } = useLocale();
  return useMemo(() => createFormatters(locale, timezone, calendar), [locale, timezone, calendar]);
}
