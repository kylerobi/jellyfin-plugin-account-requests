# Account Requests for Jellyfin

Lets people ask for an account from Jellyfin's sign-in page. You approve or deny each request in the Dashboard, and approved accounts are set up for you.

- **Request an account** link on the sign-in page, opening a two-step form: name and email first, then username and password (with confirmation). The form is built so password managers save the new login.
- **Input checks:** real-looking names only (no John/Jane Doe, "Test User", single letters or keyboard mashing), valid emails only, no throwaway inboxes (mailinator, yopmail, example.com and others). You can add your own blocked names and domains, or allow only certain email domains.
- **Approve or deny** in Dashboard → Account Requests. Denying deletes the held account; you can give a reason.
- **Default permissions:** pick the libraries and permissions new accounts get, or copy them from an existing user.
- **Seerr / Jellyseerr:** approved people get a Seerr account straight away, with their email and the Seerr permissions you choose.
- **Emails (optional):** approval and denial emails, each switched on separately, with editable subject and message, your logo and colours. Optionally an email to you when a request comes in.
- **Welcome guide:** steps written in Markdown, shown after someone sends a request and linked from the approval email. Import your steps from Wizarr's wizard export.
- **Spam protection:** an optional Cloudflare Turnstile "I'm not a robot" check, limits on requests per hour per IP and on how many can wait at once, and a hidden spam trap.

Requires **Jellyfin 12**.

## Screenshots

Screenshots are from a stock Jellyfin 12.4 web client with no custom CSS.

<p align="center">
  <img src="docs/screenshots/sign-in-link.png" width="640" alt="Jellyfin's sign-in page with a &quot;Don't have an account? Request one&quot; link under the buttons">
  <img src="docs/screenshots/signup-form.png" width="640" alt="The first step of the sign-up form: first name, last name and email">
</p>

<p align="center">
  <img src="docs/screenshots/admin-requests.png" width="800" alt="Dashboard → Account Requests: pending requests with Approve and Deny buttons, and a history of approved and denied requests">
</p>

<p align="center">
  <img src="docs/screenshots/admin-signup-page.png" width="800" alt="The Sign-up page tab: take requests, show the sign-in link, link text, sign-up address, public address, page title and intro text">
</p>

<p align="center">
  <img src="docs/screenshots/admin-new-accounts.png" width="800" alt="The New accounts tab: copy settings from a user, or choose libraries, permissions and limits">
</p>

<p align="center">
  <img src="docs/screenshots/admin-email.png" width="800" alt="The Email tab: mail server, look, approval and denial messages, and a live preview of the email">
</p>

The approval email and the welcome guide, as people see them:

<p align="center">
  <img src="docs/screenshots/approval-email.png" width="400" alt="The approval email: You're in, Alex, with the username and an Open My Media Server button">
  <img src="docs/screenshots/welcome-guide.png" width="500" alt="The welcome guide: a first step with a short list and a button, and Next to go on">
</p>

**On this page:** [Install](#install) · [Set it up](#set-it-up) · [How it works](#how-it-works) · [CAPTCHA](#captcha-cloudflare-turnstile) · [Seerr](#seerr) · [Email](#email) · [Welcome guide](#welcome-guide-and-wizarr) · [Custom CSS](#custom-css) · [Troubleshooting](#troubleshooting)

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** (Catalog → ⚙ on some versions) and add:
   - Name: `KyleRobi`
   - URL: `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest.json`
2. Install **Account Requests** from the catalog and restart Jellyfin.
3. Open **Dashboard → Account Requests** and set it up as below.

**Tabs and Menus:** Account Requests is meant to run together with [Tabs and Menus](https://github.com/kylerobi/jellyfin-plugin-tabs-and-menus). If that plugin is missing, the settings page offers to install it; if you still have Custom Tabs, it offers to replace it and keeps your tabs and settings. Account Requests works without it too.

## Set it up

The link shows up on the sign-in page after your first **Save**. Check these tabs before you do:

1. **New accounts:** choose the libraries. None are ticked at first, so an approved person would see an empty server.
2. **Sign-up page:** enter your public address if people use a different one from you. It's used in emails and links.
3. **Email (optional):** enter your mail server, press **Save and send a sample**, then tick **Email the person** for approvals, denials or both.
4. **CAPTCHA (optional):** worth turning on if your server is open to the internet.

Then send a request yourself from a private browser window, approve it, and sign in with it.

Limits you can change on the Sign-up page tab: passwords of at least 8 characters, 3 requests an hour from one IP address, and 25 requests waiting at once.

## How it works

When someone sends a request, the plugin creates their Jellyfin user straight away but **disabled and hidden**, with the password they chose. That way their password is never stored by the plugin and nobody else can take the username while the request waits. These held users show up in Dashboard → Users as disabled.

- **Approve** enables the user and applies your default permissions (or copies them from the user you picked), then creates the Seerr account and sends the email if those are switched on. If Seerr or email fails, the approval still goes through and the request shows a **Retry Seerr** or **Resend email** button.
- **Deny** deletes the held user (only if it's still disabled) and sends the denial email if switched on.

Requests (name, username, email address, IP address and your decision) are kept in `plugins/configurations/AccountRequests/requests.json`. That file and the settings file (which holds the mail password and Seerr key) aren't encrypted, but on Linux and macOS only the account Jellyfin runs as can open them. A request is removed when its Jellyfin account is deleted; denied requests stay until you click **Remove from list**.

The sign-in link is added to the bottom of the login disclaimer (Dashboard → General → Branding → Login disclaimer); anything else there is kept. The sign-up page is also at `/AccountRequests/Signup` and the welcome guide at `/AccountRequests/Welcome`, so you can share those links directly. Before uninstalling the plugin, untick **Show a link on the sign-in page** and save, so the link is taken off the sign-in page.

### CAPTCHA (Cloudflare Turnstile)

Free, and you don't need to use Cloudflare for anything else. In the Cloudflare dashboard open **Turnstile → Add widget**, enter the hostname people use to reach Jellyfin, choose **Managed**, then paste the site key and secret key on the **Sign-up page** tab, tick the box and press **Save and test**, which tells you if Cloudflare doesn't accept the secret key. The ⓘ next to the heading has the same steps. Jellyfin must be able to reach `challenges.cloudflare.com`; if it can't, sign-ups are refused rather than let through.

### Seerr

Enter Seerr's address as Jellyfin reaches it (for example `http://seerr:5055` on the same Docker network) and its API key (Seerr → Settings → General). Seerr must already be connected to this Jellyfin server. Choose whether to keep Seerr's own default permissions or set specific ones.

### Email

Any SMTP server that supports STARTTLS on port 587 (Gmail, iCloud, Outlook, Fastmail, your own). Use an app password where your provider requires one. Port 465 (TLS on connect) isn't supported.

With the [Email Hub](https://github.com/kylerobi/jellyfin-plugin-email-hub) plugin installed, you can set **Send emails with** to Email Hub. This plugin then hands over only the message, and Email Hub adds its logo, colours and banner and sends it.

Emails are wrapped in a layout with a coloured header, a card for the message and a footer. On the Email tab you can upload a logo (PNG, JPEG or GIF, up to 1 MB; it travels inside the email so mail apps that block remote images still show it) or give its address, and set an accent colour and a header colour. Untick **Use the email design** to send your own HTML as it is. The **Preview** at the bottom of the tab shows both emails and follows your edits before you save. Clear a message box and save to return to the standard message. When the server's name is Jellyfin, emails say they aren't affiliated with the official Jellyfin team.

Placeholders for subjects and messages: `{firstName}` `{lastName}` `{username}` `{email}` `{serverName}` `{serverUrl}` `{welcomeUrl}` `{seerrUrl}` `{reason}` `{accentColor}` and `{passwordResetNote}`, a "forgot your password?" line that appears only if the [Password Reset](https://github.com/kylerobi/jellyfin-plugin-password-reset) plugin is installed (it's in the default approval message).

### Welcome guide and Wizarr

<p align="center">
  <img src="docs/screenshots/admin-welcome-guide.png" width="640" alt="The Welcome guide tab: steps written in Markdown, each with a live preview, and Import from Wizarr">
</p>

Write steps in Markdown. Extras: `[[button:Text|https://link]]` makes a button, a line with `|||` starts and ends a box, and `{serverUrl}`, `{serverName}`, `{seerrUrl}` are filled in.

To bring over your Wizarr steps, export them in Wizarr (Settings → Wizard → Export) and pick the `.json` file on the Welcome guide tab. Wizarr's translation tags and button widgets are converted.

To show people which app to use on each device, the [Jellyfin App Guide](https://github.com/kylerobi/jellyfin-plugin-app-guide) plugin can add a link to its guide in the approval email and as a step in the welcome guide. Turn that on in App Guide's settings.

## Waiting-requests badge

Administrators see a small numbered badge on their avatar in Jellyfin's top bar, and an "Account Requests (N waiting)" entry in the profile menu that opens the plugin page. It checks once a minute. Turn it off with **Show how many are waiting on the admin's avatar** on the Sign-up page tab, then reload Jellyfin. The badge sits bottom-left of the avatar so it doesn't cover the corners other plugins use.

<p align="center">
  <img src="docs/screenshots/waiting-badge.png" width="480" alt="The profile menu with a red number on the avatar and an Account Requests (2 waiting) entry">
</p>

## Custom CSS

Jellyfin's own Custom CSS (Dashboard → General → Branding) styles the "Request an account" link on the sign-in page, but the sign-up form and the welcome guide are separate pages that it doesn't reach. Style them in **Dashboard → Account Requests → Appearance → Custom CSS**. That CSS loads after the built-in styles on both pages.

The quickest way is to change the variables:

| Variable | What it changes |
| --- | --- |
| `--ar-bg`, `--ar-card`, `--ar-line` | page, box and border colours |
| `--ar-text`, `--ar-muted` | text colours |
| `--ar-accent`, `--ar-accent2` | buttons, links, the step bar and the focus ring |
| `--ar-err`, `--ar-ok` | error and success colours |
| `--ar-card-radius`, `--ar-field-radius`, `--ar-button-radius` | corner roundness |
| `--ar-field-bg`, `--ar-field-border`, `--ar-button-text`, `--ar-card-shadow`, `--ar-page-glow-1`, `--ar-page-glow-2` | fields, button text, shadow and the page glow |

You can also target the page's classes (`.ar-card`, `.ar-btn`, `button`, `input`, `.ar-steps`). [examples/custom.css](examples/custom.css) is a complete example theme (dark green, pill buttons with a shine, a frosted box over Jellyfin's sign-in splash image): paste it in, press Save and reload the sign-up page. [Jellyfin-CSS](https://github.com/kylerobi/Jellyfin-CSS) has a matching Jellyfin theme, and [docs/account-requests-and-wizarr.md](https://github.com/kylerobi/Jellyfin-CSS/blob/main/docs/account-requests-and-wizarr.md) describes which parts of the plugin Jellyfin's Custom CSS reaches.

## Compatibility

- **Required:** Jellyfin 12 or newer. No other plugin is needed.
- **Optional services:** an SMTP mail server (STARTTLS on port 587) for approval and denial emails, a [Seerr](https://github.com/seerr-team/seerr) server to create the account there too, and a Cloudflare Turnstile key for spam protection.
- **Optional plugins:** [Email Hub](https://github.com/kylerobi/jellyfin-plugin-email-hub) (send the emails through its mail server and look), [Password Reset](https://github.com/kylerobi/jellyfin-plugin-password-reset) (the approval email can mention it), [Jellyfin App Guide](https://github.com/kylerobi/jellyfin-plugin-app-guide) (a link to the guide in the approval email and welcome guide) and [Wizarr Invites](https://github.com/kylerobi/jellyfin-plugin-wizarr) (welcome-guide steps can be imported from a Wizarr export file).
- **Tested with:** Jellyfin 12.4 in Docker, with Seerr, Mailpit as the mail server, and Turnstile using Cloudflare's test keys and a stand-in for its verification service. It was also loaded together with the other plugins from the KyleRobi catalog, App Guide and a real Wizarr in one server to check that the sign-in link, sign-up form and welcome guide still work. Not tested: Jellyfin before 12, a real Turnstile challenge shown on a public site, other web-client add-ons such as KefinTweaks.

## Security

- The sign-up form and the endpoint it posts to are public, because people who don't have an account yet have to reach them. They are limited per IP address per hour, the number of waiting requests can be capped, a hidden spam-trap field silently drops bots, and the optional Turnstile check blocks the request if it is on but can't be completed.
- The password someone picks is set on a **disabled, hidden** Jellyfin account straight away; the plugin never stores it. Approving enables the account and applies your defaults, and denying deletes it.
- Approving, denying and every setting need an administrator.
- The requests and settings files are readable only by the account Jellyfin runs as (Linux and macOS). They aren't encrypted, and the settings hold the mail password, Seerr key and Turnstile secret. A person's saved request and email address are removed when their Jellyfin account is deleted; denied requests are kept as a record.
- The Seerr key is never sent on to another host or port if Seerr redirects.
- Email content typed by people (names, usernames) is escaped before it is put in a page or email.

## Troubleshooting

- **No link on the sign-in page:** check that **Show a link on the sign-in page** is ticked, save, and reload the sign-in page. Custom CSS that hides the login disclaimer hides the link too.
- **An approved person sees no libraries:** choose libraries on the **New accounts** tab. That applies to people you approve from then on; for someone already approved, open **Dashboard → Users**.
- **Someone is told there have been too many requests:** several people behind one internet connection share an IP address. Raise the hourly limit on the **Sign-up page** tab.
- **Every visitor seems to have the same IP address:** add your reverse proxy under **Dashboard → Networking → Known proxies**, so Jellyfin sees the real one.
- **Emails don't arrive:** press **Save and send a sample** on the Email tab, which shows the mail server's error. Check the spam folder, and that you used an app password if your provider needs one.
- **The number on the avatar doesn't show:** reload Jellyfin. Only administrators see it.

## Updating and uninstalling

- Updates show up in the plugin catalog, and Jellyfin's **Update Plugins** scheduled task can install them for you. Restart Jellyfin after an update.
- To try new versions early, also add `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest-beta.json` as a second repository named `KyleRobi Beta`. Beta versions can have bugs; the next full release replaces them.
- **Before uninstalling**, approve or deny the requests still waiting, because their accounts stay in Dashboard → Users as disabled. Then untick **Show a link on the sign-in page** and save.

## Build

```sh
./build.sh   # uses the .NET 10 SDK Docker image; output in dist/
```
