Kannan Stores Print Desk App 1.2  (ShopDesk)  -  for the Epson L3250 shop laptop
================================================================

WHAT'S IN THIS FOLDER
  Install-ShopDesk.ps1   installer (run as administrator)
  app\                   the app itself (copied to C:\Program Files\ShopDesk)
  google-sheet-sync.gs   optional: copies the day book to your Google Sheet
  README.txt             this file


INSTALL (on the shop laptop, signed in as vipin)
  1. Unzip this folder into Downloads, so you have
     Downloads\ShopDesk\Install-ShopDesk.ps1
  2. Right-click Start > Windows PowerShell (Admin) and run:
       powershell -ExecutionPolicy Bypass -File "$env:USERPROFILE\Downloads\ShopDesk\Install-ShopDesk.ps1"
  3. Sign out, sign in as kannanstores. "Kannan Stores Print Desk App"
     opens by itself (desktop and Start menu shortcuts have that name).

  The app must live in C:\Program Files: after the lockdown script,
  the shop account can't run programs from anywhere else. The installer
  handles this. To update later, run the installer from the new folder.
  To remove: add -Uninstall at the end of the same command.

  Before installing, make sure:
   - The Epson L3250 driver is installed and the printer is plugged in
     and switched on (the installer adds the "L3250 B-W" and
     "L3250 Colour" entries from it).
   - "Epson Scan 2" is installed, for Scan and Xerox. The installer
     tells you if it can't find the scanner.
   - MS Office (Word, Excel) is installed AND has been opened once on
     each account (vipin and kannanstores), with any licence, sign-in or
     "first things first" screens finished. ShopDesk uses Office in the
     background to show and print Word, Excel and PowerPoint files; a
     half-finished first-run screen makes it hang and give up after
     2.5 minutes. (LibreOffice also works, as a fallback.)


FIRST-DAY CHECKLIST (10 minutes)
  [ ] Settings (PIN 1234) > change the PIN.
  [ ] Settings > set your rates, quick items and shop name > Save.
  [ ] Settings > check the B/W printer is "L3250 B-W" and colour is
      "L3250 Colour".
  [ ] Send a PDF to the shop WhatsApp, open WhatsApp Web in Edge on the
      kannanstores account, download it. It should appear in Print
      within a few seconds with a chime.
  [ ] Print it once in black and white, once in colour.
  [ ] Do the same with a Word file and an Excel file. The first one
      takes 10-20 seconds while Office starts in the background.
  [ ] Settings > "Two-sided test print". Follow the steps. If 2 and 4
      come out swapped, tick "reverse back pages" and save.
  [ ] Xerox one page, then try the ID card mode with an Aadhaar card.
  [ ] Scan two pages, save as PDF, then try "upload size".
  [ ] Day book: check today's total, add a lamination, try the closing.
  [ ] Help: unplug the printer USB cable for a moment and watch the
      printer status change; turn the hotspot off and watch the
      internet status change.


HOW IT WORKS
  Files      Watches the signed-in account's Downloads folder (only
             PDFs, photos and Office files, from the last 24 hours on
             first run). Printed files move to the archive after 2 hours,
             unprinted ones the next day. Both stay listed under
             "Earlier files" for reprinting. Archived files and scans
             are deleted after 15 days (Settings) so customers' Aadhaar
             copies don't pile up.
  Data       C:\ProgramData\ShopDesk  (shopdesk.db = day book, settings;
             Archive\, Scans\, Logs\). Shared by both accounts.
  Office     Word, Excel and PowerPoint files are turned into PDF by MS
             Office in the background (macros are switched off, the
             original file is never changed), then shown and printed
             like any PDF. If Office can't, the app says so and you can
             use "Open file" + "Mark as printed".
  Printing   Straight to the printer, no Windows print dialog. "Printed"
             means Windows handed the job to the printer; printer
             problems (paper, jam, offline) show while waiting.
  Two-sided  The L3250 can't flip paper itself. The app prints the
             fronts, shows Malayalam steps for turning the stack over,
             then prints the backs.
  Ink        Estimated from how much of each printed page is covered,
             against Epson's 4,500 (black) / 7,500 (colour) page yields.
             The printer doesn't report EcoTank levels, so the tanks are
             the real answer. Press "refilled" after topping up.
  Day book   Every print, xerox, ID copy and scan adds its price. Each
             entry keeps the price it was charged at, so changing rates
             doesn't change past totals. Removing an entry needs a
             reason and stays visible, struck through.
  Settings   PIN-protected. Default PIN 1234.


GOOGLE SHEET (optional)
  Follow the steps at the top of google-sheet-sync.gs, then paste the
  web app URL in Settings. New entries are sent whenever the laptop is
  online (checked every few minutes).


IF SOMETHING GOES WRONG
  Logs:  C:\ProgramData\ShopDesk\Logs\<date>.log  (Settings > Log files)
  Send the log file and a photo of the screen.
  Nothing in the app can damage the printer or Windows. If the app
  won't open, the lockdown's undo (-Undo) and this installer's
  -Uninstall are independent of each other.
