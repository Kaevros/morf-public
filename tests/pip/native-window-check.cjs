/* Real DWM/WPF validation in a disposable browser. Run browser-check.cjs first
 * to generate the video fixture. Native Messaging is tested separately. */
"use strict";
const fs = require("node:fs"), path = require("node:path"), assert = require("node:assert/strict");
const execFile = require("node:util").promisify(require("node:child_process").execFile);
const { chromium } = require(process.env.MORF_PLAYWRIGHT_MODULE);
const root = path.resolve(__dirname, "../.."), token = "0123456789abcdef0123456789abcdef";
(async () => {
  const browser = await chromium.launch({ headless: false, executablePath: process.env.MORF_CHROMIUM_EXECUTABLE,
    args: ["--autoplay-policy=no-user-gesture-required"] });
  try {
    const context = await browser.newContext({ viewport: null }); const page = await context.newPage();
    await page.route("**/*", route => route.fulfill({ contentType: "text/html; charset=utf-8",
      body: '<!doctype html><meta charset="utf-8"><title>Morf native video fixture</title><div><video muted loop width="640" height="360"></video></div><button id="open">Open</button>' }));
    await page.goto("https://video.morf.test/player");
    await page.evaluate(async data => {
      const handlers = new Set(); window.chrome ||= {};
      window.chrome.runtime = { sendMessage: async () => {}, onMessage: { addListener: fn => handlers.add(fn), removeListener: fn => handlers.delete(fn) } };
      const video = document.querySelector("video"); video.src = URL.createObjectURL(new Blob([new Uint8Array(data)], {type: "video/webm"}));
      await video.play();
    }, [...fs.readFileSync(path.join(root, "artifacts/pip-browser-checks/fixture.webm"))]);
    for (const file of ["policy.js", "content.js"]) await page.addScriptTag({path: path.join(root, "browser-extension", file)});
    await page.evaluate(token => { document.querySelector("#open").onclick = () => { window.__opened = __morfPip.open({session: token, nativePlayer: true}); }; }, token);
    const event = context.waitForEvent("page"); await page.locator("#open").click(); const pip = await event;
    await pip.waitForSelector('main[id$="-surface"]');
    const cdp = await browser.newBrowserCDPSession(); const pid = (await cdp.send("SystemInfo.getProcessInfo")).processInfo.find(process => process.type === "browser").id;
    for (const runtime of ["net", "inbox"]) {
      const output = path.join(root, "artifacts/pip-native-" + runtime); fs.mkdirSync(output, {recursive: true});
      const before = await pip.locator("video").evaluate(video => video.getVideoPlaybackQuality().totalVideoFrames);
      const executable = runtime === "net" ? path.join(root, "artifacts/dotnet/dotnet.exe") : path.join(root, "artifacts/lifecycle-checks/inbox/Checks.exe");
      const args = runtime === "net" ? ["run", "--project", "tests/Widgates.Checks", "-c", "Release", "--no-build", "--", "--native-pip", output, String(pid)] : ["--native-pip", output, String(pid)];
      const result = await execFile(executable, args, {cwd: root, windowsHide: true, timeout: 30000});
      fs.writeFileSync(path.join(output, "checks.log"), result.stdout + result.stderr); console.log(runtime, result.stdout.trim());
      const after = await pip.locator("video").evaluate(video => video.getVideoPlaybackQuality().totalVideoFrames);
      assert.ok(after > before && await pip.locator("video").evaluate(video => !video.paused), "The same browser decoder keeps playing during native-window controls and closure");
      console.log(JSON.stringify({runtime, before, after, browser: browser.version()}));
    }
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
