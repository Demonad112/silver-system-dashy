# Runbook: back up and restore the board's keys

The board keeps its keys in Windows Credential Manager, as generic credentials named `Board/<name>` for your Windows
user on this machine. Credential Manager is not covered by a file backup and does not move with a reinstall, a new PC
or a new Windows profile. **If you lose a key, the data it protects is gone, and no one can recover it.** Do this once
after the first run, and again whenever a key is added (the table below lists every key).

> The PowerShell in this runbook has not been run on Windows in CI. Check it on a test profile before you rely on it,
> and record the result in `docs/ADDY-ACTIONS.md` (A-006).

## What to back up

| Credential | What it protects | If it is lost |
|---|---|---|
| `Board/store-key` | `board.db` (SQLCipher): events, encrypted subjects, state, delta cursors | The board refuses to open `board.db` (wrong key). Delete it and start over; collectors re-read their initial window (30 days of mail) |
| `Board/audit-key` | `audit.db` encryption | The audit history can no longer be read. Move `audit.db` aside to start a new chain, and keep the old file as evidence |
| `Board/audit-hmac-key` | The audit chain's HMAC links | `audit verify` fails for every entry already written |
| `Board/mail-sender-hash-key` | Sender pseudonyms (HMAC-SHA256 of the address) on mail events | **Fails silently**: on the next start the board creates a new key. Stored events keep hashes from the old key, so VIP-sender matching misses them until they leave the 30-day window. New mail is fine |
| `Board/mail-graph-client-secret` | Graph sign-in | **No backup needed.** Create a new secret in Entra (`m365-collector-setup.md`, section 3) and store it with `Set-BoardSecret` |

Each key alone is useless without its data, and the data is useless without its key. **Keep the two apart:** files go
in your normal encrypted backup, and keys go in your password manager. Never put both in the same place.

## Helper functions (paste into PowerShell first)

Run in a normal (not elevated) PowerShell window, Windows PowerShell 5.1 or PowerShell 7, as the Windows user who runs the board.

```powershell
Add-Type -Namespace Board -Name Cred -MemberDefinition @'
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct CREDENTIAL {
    public uint Flags; public uint Type; public string TargetName; public string Comment;
    public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
    public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist;
    public uint AttributeCount; public IntPtr Attributes; public string TargetAlias; public string UserName;
}
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool CredRead(string target, uint type, uint flags, out IntPtr cred);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool CredWrite(ref CREDENTIAL cred, uint flags);
[DllImport("advapi32.dll")]
public static extern void CredFree(IntPtr cred);
'@

# The board stores values as UTF-8 (CredentialManagerSecretStore). cmdkey stores UTF-16, so do not use cmdkey for Board/* values.
function Get-BoardSecret([string]$Name) {
    $p = [IntPtr]::Zero
    if (-not [Board.Cred]::CredRead("Board/$Name", 1, 0, [ref]$p)) { return $null }
    try {
        $c = [Runtime.InteropServices.Marshal]::PtrToStructure($p, [type][Board.Cred+CREDENTIAL])
        $bytes = New-Object byte[] $c.CredentialBlobSize
        [Runtime.InteropServices.Marshal]::Copy($c.CredentialBlob, $bytes, 0, $bytes.Length)
        [Text.Encoding]::UTF8.GetString($bytes)
    } finally { [Board.Cred]::CredFree($p) }
}

function Set-BoardSecret([string]$Name, [string]$Value) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($Value)
    $blob = [Runtime.InteropServices.Marshal]::AllocHGlobal($bytes.Length)
    try {
        [Runtime.InteropServices.Marshal]::Copy($bytes, 0, $blob, $bytes.Length)
        $c = New-Object Board.Cred+CREDENTIAL
        $c.Type = 1; $c.TargetName = "Board/$Name"; $c.UserName = "board"; $c.Persist = 2
        $c.CredentialBlobSize = $bytes.Length; $c.CredentialBlob = $blob
        if (-not [Board.Cred]::CredWrite([ref]$c, 0)) { throw [ComponentModel.Win32Exception]::new() }
    } finally { [Runtime.InteropServices.Marshal]::FreeHGlobal($blob) }
}

# Short fingerprint for comparing a backup with a restore. It reveals nothing usable about the key.
function Get-BoardKeyFingerprint([string]$Value) {
    $h = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($Value))
    -join ($h[0..3] | ForEach-Object { $_.ToString('x2') })
}

$BoardKeys = 'store-key', 'audit-key', 'audit-hmac-key', 'mail-sender-hash-key'
```

## Back up

1. Turn off clipboard history for the duration: **Settings > System > Clipboard > Clipboard history: Off**, and also
   turn off "Sync across your devices".
2. Paste the helpers, then run:

   ```powershell
   foreach ($k in $BoardKeys) {
       $v = Get-BoardSecret $k
       if ($null -eq $v) { Write-Host "$k : not set (skip)"; continue }
       Set-Clipboard -Value $v
       Read-Host "$k (fingerprint $(Get-BoardKeyFingerprint $v)) is on the clipboard. Paste it into your password manager, then press Enter"
   }
   Set-Clipboard -Value ' '
   ```

3. In the password manager, make one entry per key with the title `MSP Board - <key name>` and the value in the
   password field. Note the fingerprint and the date in the notes field.
4. Back up the data files separately. Stop the board first so SQLite has flushed: copy `board.db` and `audit.db`
   (and any `-wal` / `-shm` beside them) from `%LOCALAPPDATA%\Board`, plus your config directory, into your
   normal encrypted backup.

## Restore (new PC, new Windows profile, or a reinstall)

Restore the keys **before the board's first start** on the new profile. If the board starts first, it creates new
keys: for the store and audit keys it then refuses the old files, which is loud but recoverable, but for the
sender-hash key the failure is silent.

1. Copy the data files back into `%LOCALAPPDATA%\Board`, and copy the config directory back as well.
2. Paste the helpers, then for each key:

   ```powershell
   foreach ($k in $BoardKeys) {
       $s = Read-Host "Paste $k (Enter to skip)" -AsSecureString
       $v = [Net.NetworkCredential]::new('', $s).Password
       if ($v.Length -eq 0) { continue }
       if ([Convert]::FromBase64String($v).Length -ne 32) { throw "$k does not decode to 32 bytes; not stored" }
       Set-BoardSecret $k $v
       Write-Host "$k stored, fingerprint $(Get-BoardKeyFingerprint $v)"
   }
   ```

   Compare each fingerprint with the one in the password manager entry.
3. Start the board with `--check` first. It should print `listening on ...` and exit 0, with no store or audit error.
4. Run `board-cli audit verify` and expect an intact chain. This needs the CLI to read the audit keys from
   Credential Manager (the B06d state/audit batch); before that lands, the CLI looks for DPAPI key files instead and
   cannot verify the live log.

## Rotation

The store and audit keys have no rotation path in V1: a new key means starting a new store or a new audit chain.
Rotating the sender-hash key is just deleting it, with the silent-failure effect described in the table. Do it only
on purpose, and note it in the audit notes.
