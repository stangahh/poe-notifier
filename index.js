import { open, stat } from "node:fs/promises";

const { WEBHOOK_URL, WEBHOOK_SECRET } = process.env;
const LOG_PATH =
  process.env.POE_LOG_PATH ??
  "/mnt/c/Program Files (x86)/Steam/steamapps/common/Path of Exile/logs/Client.txt";
const POLL_MS = 1000;

if (!WEBHOOK_URL || !WEBHOOK_SECRET) {
  console.error("WEBHOOK_URL and WEBHOOK_SECRET must be set (see .env.example)");
  process.exit(1);
}

const LEVEL_UP = /: (.+) \((\w+)\) is now level (\d+)/;

async function send(content) {
  try {
    const res = await fetch(WEBHOOK_URL, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "X-Webhook-Secret": WEBHOOK_SECRET,
      },
      body: JSON.stringify({ content }),
    });
    if (!res.ok) console.error(`webhook responded ${res.status}`);
  } catch (err) {
    console.error("webhook failed:", err.message);
  }
}

function handleLine(line) {
  const m = LEVEL_UP.exec(line);
  if (m) {
    const [, name, cls, level] = m;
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
