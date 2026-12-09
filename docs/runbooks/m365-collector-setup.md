# M365 collector mailbox setup (B05)

Goal: the board reads **one** mailbox (the collector mailbox) through Microsoft Graph with an app-only identity that
can read nothing else. Client mail reaches that mailbox through a server-side rule. Reference:
[RBAC for Applications in Exchange Online](https://learn.microsoft.com/exchange/permissions-exo/application-rbac).

Time: about 30 minutes. Needs: Global Admin (or Application Admin + Exchange Admin), Exchange Online PowerShell.

## 1. Collector mailbox
1. Create a shared mailbox, for example `board-collector@<your MSP domain>` (no licence needed for a shared mailbox under 50 GB).
2. Optional: a subfolder (for example `Board`) if you want the board to read only part of it. The default is `inbox`.

## 2. Server-side rule that feeds it
Pick one; both keep the original `From`, which is what the board matches on.
- **Mail flow (transport) rule**, Exchange admin center > Mail flow > Rules: *Apply this rule if* the recipient is your
  support/inbound address(es), *Do the following* **Bcc** the message to the collector mailbox. Keeps your normal inbox unchanged.
- **Inbox rule** on your support mailbox: *Redirect to* the collector mailbox (redirect, **not** forward: forward rewrites `From` to you and every message would match no client).

## 3. App registration (Entra ID)
1. Entra admin center > App registrations > New registration, name `Board collector`, single tenant, no redirect URI.
2. Note the **Application (client) ID** and **Directory (tenant) ID**.
3. Certificates & secrets > New client secret, expiry **6 months** (put a calendar reminder to rotate).
4. **Do not** add Graph `Mail.Read` application permission here, and do not grant admin consent. If someone already did,
   remove it (API permissions > Mail.Read > Remove permission, then Enterprise applications > Board collector >
   Permissions: confirm nothing tenant-wide is left). An Entra grant applies to **every** mailbox and is added on top of
   the RBAC scope below, so leaving it in place defeats the scope.

## 4. RBAC for Applications (scope to the one mailbox)
In Exchange Online PowerShell (`Connect-ExchangeOnline`):
```powershell
# Enterprise application > Board collector > Overview: Application ID and Object ID (the enterprise app's object id, not the app registration's)
New-ServicePrincipal -AppId <application-id> -ObjectId <enterprise-app-object-id> -DisplayName "Board collector"

New-ManagementScope -Name "Board collector mailbox" -RecipientRestrictionFilter "PrimarySmtpAddress -eq 'board-collector@<your MSP domain>'"

New-ManagementRoleAssignment -App <application-id> -Role "Application Mail.Read" -CustomResourceScope "Board collector mailbox"

# Verify: InScope True for the collector, False for any other mailbox
Test-ServicePrincipalAuthorization -Identity <application-id> -Resource board-collector@<your MSP domain>
Test-ServicePrincipalAuthorization -Identity <application-id> -Resource <your own mailbox>
```
Role changes can take up to 2 hours to apply (cache). A 403 from `doctor mail --online` in that window is expected.

## 5. Board configuration (on the Windows machine)
1. Store the secret (never in a file). Paste the helper functions from `key-backup-restore.md`, then run
   `Set-BoardSecret mail-graph-client-secret ([Net.NetworkCredential]::new('', (Read-Host 'Client secret' -AsSecureString)).Password)`
   and paste the secret at the prompt. Do not use `cmdkey`: it stores the value as UTF-16, but the board reads UTF-8,
   so the token request would fail with `invalid_client`. Credential Manager target names are `Board/<name>`; check
   `CredentialManagerSecretStore` if that changes.
2. Copy `config/mail.example.yaml` to `config/mail.yaml` and fill `tenant_id`, `client_id`, `mailbox` (and `folder` if not `inbox`).
3. Copy `config/network.yaml` into your config directory if it is not already there, and set `m365-graph` to `enabled: true`.
4. `board-cli doctor mail` (offline checks), then `board-cli doctor mail --online` (token + folder item count).
5. `board-cli collect --source mail --dry-run` prints per-client counts for the last 30 days without storing anything.
6. Start the board: the `mail-graph` collector runs every `interval_minutes` (default 5).

## Fallback: .eml watch folder
If the tenant blocks app registrations: set `mode: eml` and `eml.folder` in `mail.yaml`, and save messages as `.eml`
into that folder (Outlook: drag to the folder; or a Power Automate flow saving attachments of a "send as attachment"
rule). Files stay where they are: keep the folder on the BitLocker volume and prune it; the board reads headers on each
run and bodies only when you open a message.

## What the board stores
Message-ID (pointer), received time, matched client id, an HMAC of the sender address (key in Credential Manager), and
the subject encrypted. Never the body, preview or attachments. Opening a body fetches it from Graph (or the `.eml` file)
into memory and writes a `view` audit entry.
