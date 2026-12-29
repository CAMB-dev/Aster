# Aster

A Windows mail manager for people with several Outlook.com accounts. Sign in to each account once,
then switch between them instantly — or read them all together in one unified inbox.

## Features

- **Sign in once per account.** Uses Microsoft's own sign-in page in your browser (Aster never sees
  your password). Tokens are kept in a DPAPI-encrypted cache under `%LOCALAPPDATA%\Aster`, so later
  starts and account switches are silent.
- **Fast switching.** Every account and folder is in the left pane; `Ctrl+1`…`Ctrl+9` jump to an
  account's inbox, `Ctrl+0` to all inboxes. Lists you've seen show instantly, then refresh.
- **Unified inbox** across all accounts, newest first, with a colour per account.
- **Read, reply, reply all, forward, send** from any account.
- **Organise:** mark read/unread, flag, move to any folder, delete (to Deleted Items).
- **Search** the current account, or all accounts from the unified inbox.
- **Privacy:** messages render with scripts off and internet pictures blocked until you choose
  "Show pictures" (blocks tracking pixels). Links open in your normal browser.

## Requirements

- Windows 10 1809 or later, x64 or ARM64 (WebView2 runtime, included in Windows 11)
- .NET 10 SDK to build

## Setup

Microsoft requires an app registration for any app that reads Outlook mail. It's free and takes a
couple of minutes:

1. Open [App registrations in Microsoft Entra](https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade)
   and choose **New registration**. (If the portal says your account has no directory, signing up
   for a free Azure account creates one.)
2. Name it **Aster**; for supported account types pick **Personal Microsoft accounts only**.
3. Redirect URI: platform **Public client/native (mobile & desktop)**, URI `http://localhost`.
4. Register, copy the **Application (client) ID**, and paste it into Aster on first start.

No API permissions need adding in the portal: Aster asks for `Mail.ReadWrite`, `Mail.Send` and
`User.Read` when you sign in, and you approve them on Microsoft's consent page.

## Build and run

```powershell
dotnet build src/Aster.App          # x64 by default; add -p:Platform=ARM64 for ARM
dotnet run --project src/Aster.App
dotnet test --solution Aster.slnx
```

## Layout

| Project | What it is |
| --- | --- |
| `src/Aster.Core` | Mail models, the `IMailProvider` / `IMailbox` contracts every provider implements, the unified-inbox merge, safe HTML rendering, address parsing. No UI or network code. |
| `src/Aster.Outlook` | Outlook.com provider: MSAL sign-in with an encrypted token cache, and a small Microsoft Graph client (throttling retries, never sends the token outside Graph). |
| `src/Aster.App` | WinUI 3 desktop app (unpackaged). |
| `tests/*` | xUnit tests for Core and for the Outlook provider against a fake Graph server. |

Adding another service (Gmail is planned) means writing one more `IMailProvider`; the unified inbox
and UI work with it unchanged.

## Your data

Everything Aster stores is in `%LOCALAPPDATA%\Aster`: `settings.json` (the client ID),
`outlook_tokens.bin` (encrypted sign-in tokens) and the message viewer's cache. "Remove account
from Aster" (right-click an account) deletes that account's tokens; deleting the folder resets Aster.
