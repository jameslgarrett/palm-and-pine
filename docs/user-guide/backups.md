# Backups

A backup is one file with everything in the app, for every household: recipes and your own photos of them, plans, grocery lists,
preferences and accounts.
You can download one whenever you like, and the app can put one in your own [Backblaze B2](https://www.backblaze.com/cloud-storage)
storage every day.

Both are in **Master Admin** (`/admin`), in the account menu. Only administrators see it.

<img src="images/backups.jpg" width="260" alt="Master Admin with Download Backup, Restore From a File, and the backups in Backblaze B2 with Back Up Now"> <img src="images/restore-backup.jpg" width="260" alt="The question before a restore, with the date of the backup, its households, recipes and planned weeks">

## Download one

Tap **Download Backup**. You get a file such as `palm-and-pine-2026-12-25-1412.zip`. The time in its name is in UTC.

Whoever has the file can read all of it, so keep it somewhere private. Passwords are in it only as hashes, which can't be turned
back into the password. It doesn't have what isn't in the database: the sign-in of the `claude` command, and settings that Aspire
keeps, such as the keys for Backblaze or for Google sign-in.

## Restore one

1. Tap **Restore From a File…** and choose the file, or tap a backup in the list under **Backblaze B2**.
2. The app shows when it was made and what is in it. Nothing has changed yet.
3. Tap **Replace Everything**.
4. Sign in again, with the email and password you had on the day of the backup.

A restore replaces everything, for every household. What was added since then is gone. Kitchen links and Claude Desktop keys are
the ones from that day too.

- **You can go back.** With Backblaze, what is there now is saved there first. If that isn't possible, the app says so and changes
  nothing until you tap **Replace Without Saving**. Without Backblaze, it offers to download what is there now.
- **It works or it changes nothing.** The app first builds a second database from the backup, and only swaps it in when all of it
  is right. A file that is damaged or isn't a backup is refused.
- **The [log](household.md#the-log) isn't undone.** It keeps what master admins did since the backup, and gets an entry for the restore.
  Entries that were only in the file are added, and say that they came from it.
- **Older backups work.** They are brought up to date on the way. A backup from a newer version of the app is refused: update the
  app first.

### On a new computer

[Start the app](getting-started.md) there and sign in as `admin@home.local`. Then restore your file. For a backup in Backblaze,
first [enter the same four values](#every-day-to-backblaze-b2) on the new computer. Your old computer's backups are then in the
list, marked **From another copy of the app**.

## Every day to Backblaze B2

A file on the same computer is lost together with it. Backblaze B2 is storage on the internet, in an account of your own. You
need to set it up once.

**On [Backblaze's website](https://secure.backblaze.com/b2_buckets.htm):**

1. Under **Buckets**, choose **Create a Bucket**. Make it **Private**, and leave Object Lock off. Its name has to be one that nobody
   else uses.
2. Copy the bucket's **Endpoint**, such as `s3.us-west-004.backblazeb2.com`.
3. In the bucket's **Lifecycle Settings**, choose **Keep only the last version of the file**. Otherwise Backblaze only hides the
   backups that the app deletes, and keeps storing them.
4. Under **Application Keys**, choose **Add a New Application Key**. Allow access to this bucket only, with **Read and Write**.
   Backblaze shows the `applicationKey` once, so keep the page open.

**In the [Aspire dashboard](aspire-tour.md#the-dashboard):**

<img src="images/dashboard-parameter.jpg" width="640" alt="The b2-bucket parameter in the Aspire dashboard, with its value and a button to change it">

5. Under **Parameters**, open each of these. Enter its value, tick **Save to user secrets**, and select **Set parameter**. Without
   the tick, the value is gone when the app stops.

   | Parameter | Value |
   | --- | --- |
   | `b2-endpoint` | The bucket's Endpoint |
   | `b2-bucket` | The bucket's name |
   | `b2-key-id` | The `keyID` of the application key |
   | `b2-application-key` | The `applicationKey` |

6. In the **⋯** menu of `apiservice`, choose **Restart**. It makes the first backup right away.

**Master Admin** now shows the bucket and the last backup. If it doesn't, it says what is missing or what Backblaze answered.

### What happens from then on

The app makes a backup every day while it runs. If the computer was asleep or switched off, it catches up within an hour. It keeps
every backup of the last 30 days, then the last one of each month, for a year. **Back Up Now** makes an extra one, for example
before you change a lot.

If a backup doesn't arrive, **Master Admin** says why in red, and the app tries again every hour. When the second try fails too,
master admins with [notifications](household.md#notifications) hear about it on their phone, and once a day after that. Nobody hears
anything while the app isn't running, so look at the date of the last backup now and then. The app never deletes an old backup
before today's has arrived, and never touches other files in the bucket.

Two copies of the app can share a bucket. Each one only deletes its own backups. A
[second copy for trying things](testing-walkthrough.md#6-do-it-by-hand-with-the-aspire-cli) has no access to the bucket, unless you
start it with `BACKBLAZE=true`.

Next: [Kitchen display, calendar and Reminders](kitchen-display.md).
