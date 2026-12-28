import { useState } from 'react';
import { getLanguage, LANGUAGES } from '@homebell/copy';
import { DEMO } from '@homebell/mocks/native';
import { chooseLanguage } from '@/features/language';
import { useServices, useSession } from '@/services/session';
import { Banner, Button, Card, Screen, Text } from '@/ui/components';
import { Header } from '@/ui/header';

/** Mock-mode developer tools: switch scenarios (resets mock data), list demo phones. */
export default function DeveloperScreen() {
  const { mock } = useServices();
  const { signOut } = useSession();
  const [current, setCurrent] = useState(mock?.currentScenario().id ?? 'default');
  const schoolCodes = !!mock?.currentScenario().flags?.demoCodes;
  if (!mock)
    return (
      <Screen>
        <Banner tone="info" message="Developer tools are only available in mock mode." />
      </Screen>
    );
  return (
    <Screen testID="developer-screen" header={<Header title="Developer (mock)" />}>
      <Banner
        tone="warning"
        message="Mock mode: data is simulated on this phone. Switching scenario resets the data and signs you out."
      />
      <Card>
        <Text variant="label">Language (testing only)</Text>
        <Text variant="small">
          Arabic and Tamil are drafts. Changing between left-to-right and right-to-left restarts the
          app (not in Expo Go).
        </Text>
        {LANGUAGES.map((l) => (
          <Button
            key={l.code}
            title={`${getLanguage() === l.code ? '● ' : ''}${l.name} (${l.englishName})`}
            variant="secondary"
            testID={`language-${l.code}`}
            onPress={() => void chooseLanguage(l.code)}
          />
        ))}
      </Card>
      {mock.scenarios.map((s) => (
        <Card
          key={s.id}
          onPress={() => {
            mock.setScenario(s.id);
            setCurrent(s.id);
            void signOut();
          }}
          accessibilityLabel={`Scenario ${s.label}`}
          testID={`scenario-${s.id}`}
        >
          <Text variant="label">
            {current === s.id ? '● ' : ''}
            {s.label}
          </Text>
          <Text variant="muted">{s.description}</Text>
        </Card>
      ))}
      <Card>
        <Text variant="label">
          {schoolCodes
            ? `Demo phones (school number ${DEMO.signInNumber}, works every time)`
            : `Demo phones (code ${DEMO.otpCode})`}
        </Text>
        {Object.entries(DEMO.phones).map(([k, v]) => (
          <Text key={k} variant="small">
            {v} — {k}
          </Text>
        ))}
        {!schoolCodes && (
          <Text variant="small">
            School code: {DEMO.signInNumber} (for {DEMO.phones.pending})
          </Text>
        )}
        <Text variant="small">
          Invitation: {DEMO.invitationCode} (for {DEMO.phones.invited})
        </Text>
      </Card>
      <Button
        title="Reset mock data"
        variant="secondary"
        onPress={() => {
          mock.reset();
          void signOut();
        }}
      />
    </Screen>
  );
}
