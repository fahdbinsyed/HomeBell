# Demo app test sheet

For the HomeBell parent app installed from the demo APK. No SMS and no OTP. Everything is made-up data on the phone.

**School code, for every parent: `11112222`**. It works as many times as you like. Only the phone number changes.

## First, check you have the new app

Open the app while signed out. If the first screen shows an **I have a code** button, you have the new app. If it asks
for your phone number and has a **Send code** button, it is the old SMS app: uninstall it and install the new APK.

## How to sign in

1. Tap **I have a code**.
2. Type `11112222` and tap **Continue**.
3. Type the phone number from the table, including the `+`. Tap **Continue**.
4. Check the school name and tap **Confirm**.

To try another parent: **Account → Sign out**, then sign in again with the next number.

## Test parents

| #   | Phone number    | Who           | What you should see                                                        | OK? |
| --- | --------------- | ------------- | -------------------------------------------------------------------------- | --- |
| 1   | `+966500000001` | Jordan Rivera | Main test. Mia and Leo at Greenfield, Ava at Riverside                     |     |
| 2   | `+919000000005` | Casey Nguyen  | New parent: terms screen first, then one child, Zara                       |     |
| 3   | `+966500000002` | Alex Rivera   | Spouse. Account is on another phone: move it here, then see Mia and Leo    |     |
| 4   | `+966500000006` | Riley Patel   | Account is on another phone, and the app offers to move it here            |     |
| 5   | `+966500000007` | Drew Kim      | Account is on another phone, and moving is blocked for now (30-day rule)   |     |
| 6   | `+966500000003` | Morgan Lee    | Blocked by the school: cannot request a pickup                             |     |
| 7   | `+966500000004` | Taylor Brooks | Deactivated by the school: cannot request a pickup                         |     |
| 8   | `+966500000009` | Pat Moreau    | Nanny whose access has expired: cannot request a pickup                    |     |
| 9   | `+966500000008` | Quinn Adams   | The school (Hillcrest) is suspended: cannot request a pickup               |     |
| 10  | `+919000009999` | Nobody        | Not registered: the code is refused with an error message. This is correct |     |

Parents 3 and 4 show the "move" screen only once. After you move them, they sign in directly until you reset.

## Test a pickup (parent 1)

1. Request a pickup for Mia and Leo.
2. Wait about half a minute with the app open. The made-up school sends them out.
3. Confirm that the children are with you.

## Test a family invitation (one phone is enough)

1. Signed out, tap **I have an invitation from family**. Enter `GRNFD7K2QX`, then the phone `+919000000010`.
2. You reach **Waiting for approval**. Go back with the arrow at the top. Do not tap "Stop waiting".
3. Sign in as parent 1 (Jordan). Go to the **Account** tab, tap **Sam Okafor**, tap **Approve**, then **Approve** again.
   Then sign out.
4. On the first screen, tap **Check my invitation**. You are now signed in as Sam, the driver.

Two more invitation codes to try: `EXPRD00000` (expired) and `SPENT00000` (already used).

## Other situations

**Account → Developer: mock scenarios** has more, such as slow network, no network and a suspended school. Tap one: it
resets the data and signs you out. Then sign in as **parent 1**, because most of them are about Jordan.

After "Network failure" the app cannot load anything, which is the point. Close and reopen the app to get out of it.

## Start again from zero

Close the app fully (swipe it away from recent apps) and open it. Everything resets.

## What differs from the real app

In the real app a school code works once and expires, and a blocked, deactivated or expired guardian, or a parent with
children at two schools, cannot sign in with one. The demo lets them in so you can review those screens.
