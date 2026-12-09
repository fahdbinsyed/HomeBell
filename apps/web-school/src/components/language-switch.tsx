'use client';
import { languageOf, t, type LanguageCode } from '@homebell/copy';
import { Field, Select } from '@homebell/ui-web';
import { useLanguage } from '@homebell/web-core';

/** Each language under its own name. Hidden when only one is offered (real builds: English until reviews are done). */
export function LanguageSwitch({
  codes,
  onChoose,
  disabled,
  className,
}: {
  codes: readonly LanguageCode[];
  onChoose: (code: LanguageCode) => void;
  disabled?: boolean;
  className?: string;
}) {
  const current = useLanguage();
  if (codes.length < 2) return null;
  return (
    <Select
      aria-label={t('language.title')}
      className={className}
      value={current}
      disabled={disabled}
      options={codes.map((c) => ({ value: c, label: languageOf(c).name }))}
      onChange={(e) => onChoose(e.target.value as LanguageCode)}
      data-testid="language-switch"
    />
  );
}

/** A labelled language choice in a form (the language of printed letters). Hidden when only one is offered. */
export function LanguageSwitchField({
  label,
  hint,
  codes,
  value,
  onChange,
  disabled,
}: {
  label: string;
  hint?: string;
  codes: readonly LanguageCode[];
  value: LanguageCode;
  onChange: (code: LanguageCode) => void;
  disabled?: boolean;
}) {
  if (codes.length < 2) return null;
  return (
    <Field label={label} hint={hint}>
      {(p) => (
        <Select
          {...p}
          value={value}
          disabled={disabled}
          options={codes.map((c) => ({ value: c, label: languageOf(c).name }))}
          onChange={(e) => onChange(e.target.value as LanguageCode)}
        />
      )}
    </Field>
  );
}
