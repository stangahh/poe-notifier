import { open, stat } from "node:fs/promises";
import { execFile } from "node:child_process";
import { promisify } from "node:util";
import { parseLevelUp } from "./parse.js";

const { WEBHOOK_URL } = process.env;
const LOG_PATH =
  process.env.POE_LOG_PATH ??
  "/mnt/c/Program Files (x86)/Steam/steamapps/common/Path of Exile/logs/Client.txt";
const POLL_MS = 1000;

if (!WEBHOOK_URL) {
  console.error("WEBHOOK_URL must be set (see .env.example)");
  process.exit(1);
}

const run = promisify(execFile);
const MAX_UPLOAD = 9_000_000;
const CAPTURE_PS1 = new URL("./capture.ps1", import.meta.url).pathname;

// Screenshot of the PoE2 window as a JPEG Buffer, or null if capture fails.
async function screenshot(maxWidth) {
  try {
    const { stdout: winPath } = await run("wslpath", ["-w", CAPTURE_PS1]);
    const { stdout } = await run(
      "powershell.exe",
      ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", winPath.trim(),
        ...(process.env.SCREENSHOT_GAMMA ? ["-Gamma", process.env.SCREENSHOT_GAMMA] : []),
        ...(maxWidth ? ["-MaxWidth", String(maxWidth)] : [])],
      { maxBuffer: 32 * 1024 * 1024 },
    );
    return Buffer.from(stdout.trim(), "base64");
  } catch (err) {
    console.error("screenshot failed:", err.message);
    return null;
  }
}

async function send(content) {
  try {
    let shot = await screenshot();
    if (shot && shot.length > MAX_UPLOAD) shot = await screenshot(1920); // stay under Discord's upload limit
    let init;
    if (shot) {
      const form = new FormData();
      form.set("payload_json", JSON.stringify({ content }));
      form.set("files[0]", new Blob([shot], { type: "image/jpeg" }), "screenshot.jpg");
      init = { method: "POST", body: form };
    } else {
      init = {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ content }),
      };
    }
    const res = await fetch(WEBHOOK_URL, init);
    if (!res.ok) console.error(`webhook responded ${res.status}`);
  } catch (err) {
    console.error("webhook failed:", err.message);
  }
}

function handleLine(line) {
  const ev = parseLevelUp(line);
  if (ev) {
    const { name, cls, level } = ev;
    console.log(`${name} (${cls}) level ${level}`);
    send(`🎉 **${name}** (${cls}) is now level **${level}**`);
  }
}

// Poll for appended bytes rather than fs.watch, which is unreliable on /mnt/c.
let offset = (await stat(LOG_PATH)).size; // start at end: don't replay history
let partial = "";
console.log(`watching ${LOG_PATH}`);

setInterval(async () => {
  try {
    const { size } = await stat(LOG_PATH);
    if (size < offset) offset = 0; // log was truncated/rotated
    if (size === offset) return;

    const fh = await open(LOG_PATH, "r");
    try {
      const buf = Buffer.alloc(size - offset);
      await fh.read(buf, 0, buf.length, offset);
      offset = size;
      const lines = (partial + buf.toString("utf8")).split("\n");
      partial = lines.pop(); // last piece may be an incomplete line
      lines.forEach(handleLine);
    } finally {
      await fh.close();
    }
  } catch (err) {
    console.error("read failed:", err.message);
  }
}, POLL_MS);
