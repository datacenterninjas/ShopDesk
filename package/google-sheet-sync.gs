/**
 * ShopDesk -> Google Sheet copy of the day book.
 *
 * Setup (once, on your own Google account):
 *  1. Create a new Google Sheet, e.g. "Shop day book".
 *  2. Extensions > Apps Script. Delete what's there and paste this whole file. Save.
 *  3. Deploy > New deployment > type "Web app".
 *       Execute as: Me
 *       Who has access: Anyone
 *     Click Deploy, allow access, and copy the "Web app URL".
 *  4. In ShopDesk: Settings > "Google Sheet copy" > paste the URL > Save.
 *     Then press "Send to Google Sheet now" to test.
 *
 * The app sends new and changed entries whenever the laptop is online.
 * Removed entries are updated in place (column "voided"), never deleted.
 * Anyone with the URL could add rows, so keep it private.
 */

var ENTRY_HEADERS = ['id', 'time', 'day', 'kind', 'item', 'pages', 'copies', 'colour', 'rate', 'amount',
                     'normal amount', 'price changed because', 'voided', 'void reason', 'account'];
var CLOSING_HEADERS = ['day', 'expected', 'cash', 'upi', 'difference'];

function doPost(e) {
  var lock = LockService.getScriptLock();
  lock.waitLock(30000);
  try {
    var data = JSON.parse(e.postData.contents);
    var ss = SpreadsheetApp.getActiveSpreadsheet();

    var entries = sheet_(ss, 'Entries', ENTRY_HEADERS);
    var ids = keys_(entries);
    (data.entries || []).forEach(function (x) {
      var row = [x.id, x.ts, x.day, x.kind, x.item, x.pages, x.copies, x.color ? 'colour' : 'b/w', x.rate, x.amount,
                 x.listAmount, x.overrideReason || '', x.voided ? 'yes' : '', x.voidReason || '', x.user || ''];
      upsert_(entries, ids, x.id, row);
    });

    var closings = sheet_(ss, 'Closings', CLOSING_HEADERS);
    var days = keys_(closings);
    (data.closings || []).forEach(function (c) {
      upsert_(closings, days, c.day, [c.day, c.expected, c.cash, c.upi, (c.cash + c.upi) - c.expected]);
    });

    return ContentService.createTextOutput('OK');
  } finally {
    lock.releaseLock();
  }
}

function sheet_(ss, name, headers) {
  var sh = ss.getSheetByName(name) || ss.insertSheet(name);
  if (sh.getLastRow() === 0) {
    sh.appendRow(headers);
    sh.setFrozenRows(1);
  }
  return sh;
}

function keys_(sh) {
  var n = sh.getLastRow() - 1;
  if (n <= 0) return [];
  return sh.getRange(2, 1, n, 1).getValues().map(function (r) { return String(r[0]); });
}

function upsert_(sh, keys, key, row) {
  var i = keys.indexOf(String(key));
  if (i >= 0) {
    sh.getRange(i + 2, 1, 1, row.length).setValues([row]);
  } else {
    sh.appendRow(row);
    keys.push(String(key));
  }
}
