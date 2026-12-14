import { forwardRef } from 'react';
import { TextInput } from './controls';

export interface DatePickerProps {
  id: string;
  value: string | null | undefined;
  onChange: (value: string | null) => void;
  min?: string;
  max?: string;
  withTime?: boolean;
  disabled?: boolean;
  'aria-invalid'?: boolean;
  'aria-describedby'?: string;
  'aria-required'?: boolean;
}

/**
 * Date picker using the native control for reliable keyboard, screen-reader and mobile support.
 * Values are always ISO (YYYY-MM-DD / YYYY-MM-DDTHH:mm); min/max prevent invalid ranges (spec §5.6).
 */
export const DatePicker = forwardRef<HTMLInputElement, DatePickerProps>(function DatePicker({ value, onChange, withTime, ...props }, ref) {
  return (
    <TextInput
      ref={ref}
      type={withTime ? 'datetime-local' : 'date'}
      value={value ?? ''}
      onChange={(e) => onChange(e.target.value || null)}
      {...props}
    />
  );
});
