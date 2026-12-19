# ShopDesk — Kannan Stores Print Desk App

A Windows app for a small print and photocopy shop, built for an Epson L3250 on a Windows 10 laptop. The screens are in Malayalam.

- **Print**: customer files (PDF, photos, Word, Excel, PowerPoint; Office files are converted through MS Office) downloaded from WhatsApp Web or email appear in an inbox with a preview. Print copies, black-and-white or colour, page ranges, guided two-sided printing, card-size and two-on-one-page photo layouts. Printed / not printed status; old files are archived and auto-deleted.
- **Xerox**: copy through the scanner, including an ID card mode (both sides on one A4 at actual size).
- **Scan**: multi-page PDF or JPG, and copies shrunk to upload sizes (e.g. under 50 KB).
- **Day book**: every job is priced from a PIN-protected rate card; totals for today, this week and this month; closing-time cash and UPI check; optional copy to a Google Sheet.
- **Help**: printer and hotspot/internet status, ink estimate, and a guide to the L3250's warning lights.

## Repository layout

```
src/                     C# / .NET 8 WPF app
  Core/                  database, files, rendering, printing, scanning, network
  Views/                 screens (Print, Xerox, Scan, Day book, Help, Settings)
package/
  Install-ShopDesk.ps1   installer for the shop laptop (run as administrator)
  google-sheet-sync.gs   Apps Script that receives the day book
  README.txt             install and first-day checklist
```

## Build

Needs the .NET 8 SDK (Windows, or Linux/macOS with `EnableWindowsTargeting`, already set in the project).

```
cd src
dotnet publish -c Release -o ../package/app
```

Then zip the `package` folder and follow `package/README.txt` on the shop laptop.

Data lives in `C:\ProgramData\ShopDesk` (SQLite database, archive, scans, logs).
