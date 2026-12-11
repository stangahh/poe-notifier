import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { parseLevelUp } from "../parse.js";

// Real fragments from PoE1 and PoE2 Client.txt (CRLF line endings, as on disk).
const lines = readFileSync(new URL("./fixtures/client-fragment.txt", import.meta.url), "utf8").split("\n");
const events = lines.map(parseLevelUp).filter(Boolean);

test("extracts every level-up from real log fragments, nothing else", () => {
  assert.deepEqual(events, [
    { name: "Ultrafrost", cls: "Templar", level: 2 },
    { name: "Capybera", cls: "Marauder", level: 3 },
    { name: "Stack", cls: "Gemling Legionnaire", level: 24 },
    { name: "Capybera", cls: "Witch", level: 3 },
    { name: "Stack", cls: "Mercenary", level: 3 },
  ]);
});

test("handles CRLF line endings", () => {
  const line = "2024/07/28 14:53:50 1 cff [INFO Client 1] : Bob (Witch) is now level 12\r";
  assert.deepEqual(parseLevelUp(line), { name: "Bob", cls: "Witch", level: 12 });
});

test("ignores deaths and ordinary lines", () => {
  assert.equal(parseLevelUp("2024/12/07 08:52:52 1 3ef [INFO Client 1] : Bob has been slain."), null);
  assert.equal(parseLevelUp("2024/07/28 14:41:29 ***** LOG FILE OPENING *****"), null);
});

test("ignores chat messages that imitate a level-up (synthetic)", () => {
  assert.equal(parseLevelUp("2024/12/07 22:02:27 1 3ef [INFO Client 1] #Eve: Bob (Witch) is now level 99"), null);
  assert.equal(parseLevelUp("2024/12/07 22:02:27 1 3ef [INFO Client 1] @From Eve: x : Bob (Witch) is now level 99 lol"), null);
});
