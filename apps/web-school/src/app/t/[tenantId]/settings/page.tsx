'use client';
import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { unwrap } from '@homebell/api-client';
import { displayNameFormatValues, type TenantSettings } from '@homebell/contracts';
import {
  Banner,
  Button,
  Card,
  Checkbox,
  Field,
  Input,
  PageHeader,
  Select,
  Switch,
  useToast,
  ErrorState,
  LoadingState,
} from '@homebell/ui-web';
import { ApiError, meKey, messageFor, useApi } from '@homebell/web-core';
import { ClassesManager } from '@/components/classes-manager';
import { schoolKey, useSchool } from '@/lib/school';
import { availableLanguages, formatDate, languageOf, t, type LanguageCode } from '@homebell/copy';

/** Monday to Sunday in the chosen language (1 January 2024 was a Monday). */
const dayName = (i: number) => formatDate(`2024-01-0${i + 1}`, { weekday: 'short' });

export default function SettingsPage() {
  const { tenantId, can, canWrite, has } = useSchool();
  const { client } = useApi();
  const qc = useQueryClient();
  const toast = useToast();
  const key = schoolKey(tenantId, 'settings');
  const settings = useQuery({
    queryKey: key,
    queryFn: async () => {
      const r = await client.GET('/v1/t/{tenantId}/settings', { params: { path: { tenantId } } });
      return { s: await unwrap(Promise.resolve(r)), etag: r.response.headers.get('ETag') };
    },
  });
  const [s, setS] = useState<TenantSettings | null>(null);
  useEffect(() => {
    if (settings.data) setS(structuredClone(settings.data.s));
  }, [settings.data]);
  const writable = canWrite && can('school.settings.write');
  const save = useMutation({
    mutationFn: () =>
      unwrap(
        client.PUT('/v1/t/{tenantId}/settings', {
          params: { path: { tenantId }, header: { 'If-Match': settings.data?.etag ?? undefined } },
          body: s!,
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: key });
      // The language list in the header comes from the signed-in user's school list.
      void qc.invalidateQueries({ queryKey: meKey });
      toast(t('school.settings.settingsSaved'));
    },
    onError: (e) => {
      if (e instanceof ApiError && e.code === 'PRECONDITION_FAILED')
        void qc.invalidateQueries({ queryKey: key });
    },
  });
  if (settings.isPending || !s) return <LoadingState rows={8} />;
  if (settings.error)
    return <ErrorState message={messageFor(settings.error)} onRetry={() => settings.refetch()} />;
  const up = (fn: (x: TenantSettings) => void) =>
    setS((prev) => {
      const n = structuredClone(prev!);
      fn(n);
      return n;
    });
  const windowFor = (day: number) => s.dismissal.windows.find((w) => w.dayOfWeek === day);
  // Languages this build offers (drafts only in mock and development builds); the school turns them on.
  const offered = availableLanguages();
  const schoolLangs = (s.languages ?? [s.locale]).filter((c) => offered.some((l) => l.code === c));

  return (
    <>
      <PageHeader
        title={t('school.settings.settings')}
        description={t('school.settings.dismissalRulesTvDisplay')}
        actions={
          writable && (
            <>
              <Button
                variant="secondary"
                disabled={save.isPending}
                onClick={() => {
                  setS(structuredClone(settings.data.s));
                  save.reset();
                }}
              >
                {t('school.settings.discard')}
              </Button>
              <Button loading={save.isPending} onClick={() => save.mutate()}>
                {t('school.settings.saveSettings')}
              </Button>
            </>
          )
        }
      />
      {save.error && (
        <div className="mb-4">
          <Banner tone="danger">{messageFor(save.error)}</Banner>
        </div>
      )}
      <fieldset disabled={!writable} className="flex min-w-0 flex-col gap-5">
        <div className="grid items-start gap-5 md:grid-cols-2 xl:grid-cols-3">
          <div className="flex min-w-0 flex-col gap-5">
            {offered.length > 1 && (
              <Card
                title={t('school.settings.languages')}
                description={t('school.settings.languagesHint')}
              >
                <div className="flex flex-col gap-4">
                  <fieldset className="flex flex-col gap-2">
                    <legend className="mb-1 text-sm font-medium">
                      {t('school.settings.languagesOn')}
                    </legend>
                    {offered.map((l) => {
                      const on = schoolLangs.includes(l.code);
                      return (
                        <Checkbox
                          key={l.code}
                          label={l.name}
                          checked={on}
                          // The list is never empty: the last language cannot be turned off.
                          disabled={on && schoolLangs.length === 1}
                          onChange={(e) =>
                            up((x) => {
                              const list = (x.languages ?? [x.locale]).filter((c) => c !== l.code);
                              if (e.target.checked) list.push(l.code);
                              x.languages = offered
                                .map((o) => o.code)
                                .filter((c) => list.includes(c));
                              // Turning off the default moves it to the first language left on.
                              if (!x.languages.includes(x.locale)) x.locale = x.languages[0]!;
                            })
                          }
                        />
                      );
                    })}
                  </fieldset>
                  <Field
                    label={t('school.settings.defaultLanguage')}
                    hint={t('school.settings.defaultLanguageHint')}
                  >
                    {(p) => (
                      <Select
                        {...p}
                        value={s.locale}
                        onChange={(e) =>
                          up((x) => {
                            x.locale = e.target.value as LanguageCode;
                          })
                        }
                        options={schoolLangs.map((c) => ({ value: c, label: languageOf(c).name }))}
                      />
                    )}
                  </Field>
                </div>
              </Card>
            )}
            <Card title={t('school.settings.schoolProfile')}>
              <div className="grid gap-4 sm:grid-cols-2">
                <Field
                  label={t('school.settings.schoolName')}
                  hint={t('school.settings.shownOnTheTv')}
                >
                  {(p) => (
                    <Input
                      {...p}
                      value={s.branding.displayName}
                      onChange={(e) =>
                        up((x) => {
                          x.branding.displayName = e.target.value;
                        })
                      }
                    />
                  )}
                </Field>
                <Field
                  label={t('school.settings.brandColour')}
                  hint={has('branding.custom') ? undefined : t('school.settings.noBranding')}
                >
                  {(p) => (
                    <Input
                      {...p}
                      type="color"
                      disabled={!has('branding.custom')}
                      value={s.branding.primaryColor ?? '#0E5E57'}
                      onChange={(e) =>
                        up((x) => {
                          x.branding.primaryColor = e.target.value.toUpperCase();
                        })
                      }
                    />
                  )}
                </Field>
              </div>
            </Card>
            <Card
              title={t('school.settings.dismissalWindows')}
              description={t('school.settings.guardiansCanRequestPickup')}
            >
              <div className="flex flex-col gap-3">
                {[0, 1, 2, 3, 4, 5, 6].map((i) => {
                  const d = dayName(i);
                  const w = windowFor(i + 1);
                  return (
                    <div
                      key={i}
                      className="grid grid-cols-[34px_auto_minmax(0,1fr)_minmax(0,1fr)] items-center gap-2"
                    >
                      <span className="text-sm font-medium">{d}</span>
                      <input
                        type="checkbox"
                        aria-label={t('school.settings.openOn', { day: d })}
                        className="size-4 accent-primary"
                        checked={!!w}
                        onChange={(e) =>
                          up((x) => {
                            x.dismissal.windows = e.target.checked
                              ? [
                                  ...x.dismissal.windows,
                                  { dayOfWeek: i + 1, opensAt: '14:30', closesAt: '16:00' },
                                ]
                              : x.dismissal.windows.filter((y) => y.dayOfWeek !== i + 1);
                          })
                        }
                      />
                      <Input
                        type="time"
                        aria-label={t('school.settings.opens', { day: d })}
                        disabled={!w}
                        value={w?.opensAt ?? ''}
                        onChange={(e) =>
                          up((x) => {
                            x.dismissal.windows.find((y) => y.dayOfWeek === i + 1)!.opensAt =
                              e.target.value;
                          })
                        }
                      />
                      <Input
                        type="time"
                        aria-label={t('school.settings.closes', { day: d })}
                        disabled={!w}
                        value={w?.closesAt ?? ''}
                        onChange={(e) =>
                          up((x) => {
                            x.dismissal.windows.find((y) => y.dayOfWeek === i + 1)!.closesAt =
                              e.target.value;
                          })
                        }
                      />
                    </div>
                  );
                })}
              </div>
            </Card>
          </div>
          <Card title={t('school.settings.pickupAndAlerts')}>
            <div className="flex flex-col gap-5">
              <Switch
                label={t('school.settings.useTheSentOut')}
                description={t('school.settings.optionalLetsDispatchersMark')}
                checked={s.dismissal.sentOutStepEnabled}
                disabled={!has('dismissal.sent_out_step')}
                onChange={(v) =>
                  up((x) => {
                    x.dismissal.sentOutStepEnabled = v;
                  })
                }
              />
              <div className="grid gap-4 sm:grid-cols-2">
                <Field
                  label={t('school.settings.reminderAfterMin')}
                  hint={t('school.settings.pushReminderToConfirm')}
                >
                  {(p) => (
                    <Input
                      {...p}
                      type="number"
                      min={1}
                      max={30}
                      value={s.dismissal.timeouts.sentOutReminderMinutes}
                      onChange={(e) =>
                        up((x) => {
                          x.dismissal.timeouts.sentOutReminderMinutes = Number(e.target.value);
                        })
                      }
                    />
                  )}
                </Field>
                <Field
                  label={t('school.settings.followUpAfterMin')}
                  hint={t('school.settings.unconfirmedRequestsMoveTo')}
                >
                  {(p) => (
                    <Input
                      {...p}
                      type="number"
                      min={5}
                      max={60}
                      value={s.dismissal.timeouts.sentOutExceptionMinutes}
                      onChange={(e) =>
                        up((x) => {
                          x.dismissal.timeouts.sentOutExceptionMinutes = Number(e.target.value);
                        })
                      }
                    />
                  )}
                </Field>
                <Field
                  label={t('school.settings.flagAsWaitingLong')}
                  hint={t('school.settings.showsTheRequestAs')}
                >
                  {(p) => (
                    <Input
                      {...p}
                      type="number"
                      min={10}
                      max={120}
                      value={s.dismissal.timeouts.requestedStaleMinutes}
                      onChange={(e) =>
                        up((x) => {
                          x.dismissal.timeouts.requestedStaleMinutes = Number(e.target.value);
                        })
                      }
                    />
                  )}
                </Field>
                <Field
                  label={t('school.settings.endOfDay')}
                  hint={t('school.settings.openRequestsBecomeFollow')}
                >
                  {(p) => (
                    <Input
                      {...p}
                      type="time"
                      value={s.dismissal.timeouts.endOfDayTime}
                      onChange={(e) =>
                        up((x) => {
                          x.dismissal.timeouts.endOfDayTime = e.target.value;
                        })
                      }
                    />
                  )}
                </Field>
              </div>
              <div className="flex flex-col gap-4">
                <Switch
                  label={t('school.settings.locationCheckParentMust')}
                  description={
                    has('dismissal.location_rule') ? undefined : t('school.settings.notInPlan')
                  }
                  checked={s.locationRule.enabled}
                  disabled={!has('dismissal.location_rule')}
                  onChange={(v) =>
                    up((x) => {
                      x.locationRule.enabled = v;
                      if (v && !x.locationRule.center)
                        x.locationRule.center = { lat: 40.7128, lng: -74.006 };
                    })
                  }
                />
                {s.locationRule.enabled && (
                  <div className="grid gap-4 sm:grid-cols-2">
                    <Field label={t('school.settings.schoolLatitude')}>
                      {(p) => (
                        <Input
                          {...p}
                          type="number"
                          step="0.0001"
                          value={s.locationRule.center?.lat ?? ''}
                          onChange={(e) =>
                            up((x) => {
                              x.locationRule.center = {
                                lat: Number(e.target.value),
                                lng: x.locationRule.center?.lng ?? 0,
                              };
                            })
                          }
                        />
                      )}
                    </Field>
                    <Field label={t('school.settings.schoolLongitude')}>
                      {(p) => (
                        <Input
                          {...p}
                          type="number"
                          step="0.0001"
                          value={s.locationRule.center?.lng ?? ''}
                          onChange={(e) =>
                            up((x) => {
                              x.locationRule.center = {
                                lat: x.locationRule.center?.lat ?? 0,
                                lng: Number(e.target.value),
                              };
                            })
                          }
                        />
                      )}
                    </Field>
                    <Field label={t('school.settings.radiusM')}>
                      {(p) => (
                        <Input
                          {...p}
                          type="number"
                          min={50}
                          max={5000}
                          value={s.locationRule.radiusMeters}
                          onChange={(e) =>
                            up((x) => {
                              x.locationRule.radiusMeters = Number(e.target.value);
                            })
                          }
                        />
                      )}
                    </Field>
                    <Field label={t('school.settings.requiredAccuracyM')}>
                      {(p) => (
                        <Input
                          {...p}
                          type="number"
                          min={10}
                          max={1000}
                          value={s.locationRule.maxAccuracyMeters}
                          onChange={(e) =>
                            up((x) => {
                              x.locationRule.maxAccuracyMeters = Number(e.target.value);
                            })
                          }
                        />
                      )}
                    </Field>
                  </div>
                )}
              </div>
            </div>
          </Card>
          <Card title={t('school.settings.tvDisplay')}>
            <div className="flex flex-col gap-4">
              <Field label={t('school.settings.nameShownOnThe')}>
                {(p) => (
                  <Select
                    {...p}
                    value={s.display.nameFormat}
                    onChange={(e) =>
                      up((x) => {
                        x.display.nameFormat = e.target
                          .value as TenantSettings['display']['nameFormat'];
                      })
                    }
                    options={displayNameFormatValues.map((v) => ({
                      value: v,
                      label: t(`school.settings.nameFormat.${v}`),
                    }))}
                  />
                )}
              </Field>
              <Switch
                label={t('school.settings.showClass')}
                checked={s.display.showClass}
                onChange={(v) =>
                  up((x) => {
                    x.display.showClass = v;
                  })
                }
              />
              <Switch
                label={t('school.settings.showSection')}
                checked={s.display.showSection}
                disabled={!s.display.showClass}
                onChange={(v) =>
                  up((x) => {
                    x.display.showSection = v;
                  })
                }
              />
              <Field label={t('school.settings.theme')}>
                {(p) => (
                  <Select
                    {...p}
                    value={s.display.theme}
                    onChange={(e) =>
                      up((x) => {
                        x.display.theme = e.target.value as 'light';
                      })
                    }
                    options={[
                      { value: 'dark', label: t('school.settings.darkRecommendedOutdoors') },
                      { value: 'light', label: t('school.settings.light') },
                      { value: 'auto', label: t('school.settings.followScreen') },
                    ]}
                  />
                )}
              </Field>
              <p className="text-xs text-text-muted">{t('school.settings.theTvNeverShows')}</p>
            </div>
          </Card>
        </div>
        <Card title={t('school.settings.notificationsSecurity')}>
          <div className="flex flex-col gap-4">
            <Switch
              label={t('school.settings.dailyUnresolvedPickupDigest')}
              description={t('school.settings.emailedToSchoolAdmins')}
              checked={s.notifications.dailyDigestEnabled}
              onChange={(v) =>
                up((x) => {
                  x.notifications.dailyDigestEnabled = v;
                })
              }
            />
            <Switch
              label={t('school.settings.requireTwoStepVerification')}
              checked={s.security.staffMfaRequired}
              onChange={(v) =>
                up((x) => {
                  x.security.staffMfaRequired = v;
                })
              }
            />
          </div>
        </Card>
      </fieldset>
      <div className="mt-5">
        <ClassesManager />
      </div>
    </>
  );
}
