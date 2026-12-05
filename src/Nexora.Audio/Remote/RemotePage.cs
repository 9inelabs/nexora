namespace Nexora.Audio.Remote;

/// <summary>
/// The remote's one web page: plain HTML and script, nothing to install. Musicians get their monitor mix on a phone;
/// engineers and administrators get the tablet desk (mixer, channel page, sends, routing, scenes, recorder). It can be
/// added to the home screen like an app.
/// </summary>
public static class RemotePage
{
    public const string Manifest = """
{
  "name": "NEX-Audio remote",
  "short_name": "NEX-Audio",
  "start_url": "/",
  "display": "standalone",
  "orientation": "any",
  "background_color": "#16171a",
  "theme_color": "#16171a",
  "icons": [{ "src": "/icon.svg", "sizes": "any", "type": "image/svg+xml", "purpose": "any" }]
}
""";

    public const string Icon = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96"><rect width="96" height="96" rx="20" fill="#16171a"/><g fill="none" stroke="#d1a54b" stroke-width="6" stroke-linecap="round"><path d="M26 22v52M48 22v52M70 22v52"/></g><g fill="#eceef2"><rect x="18" y="52" width="16" height="10" rx="3"/><rect x="40" y="32" width="16" height="10" rx="3"/><rect x="62" y="44" width="16" height="10" rx="3"/></g></svg>
""";

    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no, viewport-fit=cover">
<meta name="theme-color" content="#16171a">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<meta name="apple-mobile-web-app-title" content="NEX-Audio">
<link rel="manifest" href="/manifest.webmanifest">
<link rel="icon" href="/icon.svg">
<link rel="apple-touch-icon" href="/icon.svg">
<title>NEX-Audio remote</title>
<style>
:root { --bg:#16171a; --s1:#1e2024; --s2:#262930; --s3:#30343c; --line:#353a43; --t1:#eceef2; --t2:#a4aab5; --t3:#6f7682; --gold:#d1a54b; --red:#e0574f; --green:#4fbf7a; --amber:#e4b54a; --blue:#5b9bd5; }
* { box-sizing:border-box; -webkit-tap-highlight-color:transparent; }
[hidden] { display:none !important; }
html,body { margin:0; background:var(--bg); color:var(--t1); font:15px/1.35 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif; -webkit-user-select:none; user-select:none; }
input { -webkit-user-select:text; user-select:text; }
header { position:sticky; top:0; z-index:5; background:var(--bg); border-bottom:1px solid var(--line); padding:10px 16px; padding-top:max(10px, env(safe-area-inset-top)); display:flex; align-items:center; gap:12px; }
header .brand { font-weight:800; letter-spacing:.06em; font-size:13px; color:var(--gold); }
header .title { font-weight:700; font-size:17px; flex:1; overflow:hidden; white-space:nowrap; text-overflow:ellipsis; }
header .who { font-size:12px; color:var(--t2); background:var(--s2); border:1px solid var(--line); border-radius:20px; padding:4px 10px; white-space:nowrap; }
header .dot { width:9px; height:9px; border-radius:50%; background:var(--green); flex:none; }
body.offline header .dot { background:var(--red); }
nav { display:flex; gap:4px; padding:8px 12px; border-bottom:1px solid var(--line); overflow-x:auto; background:var(--bg); position:sticky; top:52px; z-index:4; }
nav button { flex:none; background:transparent; border-color:transparent; color:var(--t2); }
nav button.sel { background:var(--s2); border-color:var(--line); color:var(--gold); }
main { padding:14px 16px 60px; max-width:1400px; margin:0 auto; }
main.narrow { max-width:900px; }
h2 { font-size:12px; letter-spacing:.08em; color:var(--t3); font-weight:700; margin:18px 0 8px; text-transform:uppercase; }
h2:first-child { margin-top:4px; }
.card { background:var(--s1); border:1px solid var(--line); border-radius:12px; padding:14px; }
.cards { display:grid; grid-template-columns:repeat(auto-fill,minmax(300px,1fr)); gap:12px; align-items:start; }
.cards .card.wide { grid-column:span 2; }
@media (max-width:700px) { .cards .card.wide { grid-column:auto; } }
.card h3 { margin:0 0 10px; font-size:13px; letter-spacing:.06em; text-transform:uppercase; color:var(--t2); display:flex; align-items:center; gap:8px; }
.card h3 .sp { flex:1; }
.pick { display:grid; grid-template-columns:repeat(auto-fill,minmax(150px,1fr)); gap:10px; }
.pick button { height:64px; font-size:16px; font-weight:700; }
button { background:var(--s2); color:var(--t1); border:1px solid var(--line); border-radius:10px; padding:8px 14px; font:inherit; font-weight:600; cursor:pointer; touch-action:manipulation; }
button:active { background:var(--s3); }
button.gold { background:var(--gold); color:#1b1406; border-color:var(--gold); }
button.red { background:var(--red); color:#fff; border-color:var(--red); }
button.small { padding:6px 10px; font-size:13px; }
button.on { background:var(--green); border-color:var(--green); color:#07180e; }
button.off { background:var(--red); border-color:var(--red); color:#200605; }
button.solo { background:var(--amber); border-color:var(--amber); color:#241a04; }
button.chip { border-radius:20px; padding:6px 12px; font-size:13px; }
button.chip.sel { border-color:var(--gold); color:var(--gold); }
button:disabled { opacity:.45; }
input[type=password],input[type=tel],input[type=text] { background:var(--s2); border:1px solid var(--line); color:var(--t1); border-radius:10px; padding:10px 12px; font-size:16px; }
input.pin { font-size:20px; letter-spacing:.3em; width:150px; text-align:center; }
select { background:var(--s2); border:1px solid var(--line); color:var(--t1); border-radius:10px; padding:8px 10px; font:inherit; }
.note { color:var(--t2); font-size:13px; }
.faint { color:var(--t3); font-size:12px; }
.err { color:var(--red); font-weight:600; min-height:20px; margin-top:8px; }
.bar { display:flex; gap:10px; align-items:center; flex-wrap:wrap; }
.bar .sp { flex:1; }
/* Rows (phones, musicians) */
.row { display:grid; grid-template-columns:minmax(84px,130px) 1fr 54px auto; align-items:center; gap:10px; padding:10px 0; border-bottom:1px solid var(--line); }
.row:last-child { border-bottom:none; }
.name { font-weight:650; overflow:hidden; white-space:nowrap; text-overflow:ellipsis; display:flex; align-items:center; gap:8px; }
.name i { width:4px; height:22px; border-radius:2px; background:var(--t3); flex:none; }
svg.ic { width:16px; height:16px; fill:none; stroke:var(--t2); stroke-width:1.8; stroke-linecap:round; stroke-linejoin:round; flex:none; }
.db { font:600 13px ui-monospace,Consolas,monospace; color:var(--t2); text-align:right; }
.row .btns { display:flex; gap:6px; }
.row .btns button { min-width:52px; padding:9px 8px; font-size:13px; }
.track { position:relative; }
.hmeter { position:absolute; left:0; right:0; bottom:-5px; height:3px; border-radius:2px; background:var(--s3); overflow:hidden; }
.hmeter b { display:block; height:100%; width:0; background:var(--green); transition:width .08s linear; }
input[type=range] { -webkit-appearance:none; appearance:none; width:100%; height:38px; background:transparent; margin:0; touch-action:none; }
input[type=range]::-webkit-slider-runnable-track { height:8px; background:var(--s3); border-radius:4px; }
input[type=range]::-moz-range-track { height:8px; background:var(--s3); border-radius:4px; }
input[type=range]::-webkit-slider-thumb { -webkit-appearance:none; width:30px; height:30px; margin-top:-11px; border-radius:8px; background:var(--t1); border:3px solid var(--gold); }
input[type=range]::-moz-range-thumb { width:26px; height:26px; border-radius:8px; background:var(--t1); border:3px solid var(--gold); }
.master { border-color:var(--gold); }
/* Strips (tablet) */
.bank { display:flex; gap:6px; overflow-x:auto; padding-bottom:8px; scroll-snap-type:x proximity; }
.strip { flex:none; width:84px; background:var(--s1); border:1px solid var(--line); border-radius:10px; padding:6px; display:flex; flex-direction:column; gap:6px; align-items:stretch; scroll-snap-align:start; position:relative; }
.strip .top { border-radius:6px; padding:5px 4px; background:var(--s2); text-align:center; cursor:pointer; border-top:3px solid var(--t3); min-height:46px; }
.strip .top .num { font-size:10px; color:var(--t3); display:flex; justify-content:center; gap:4px; align-items:center; }
.strip .top .nm { font-size:12px; font-weight:700; overflow:hidden; white-space:nowrap; text-overflow:ellipsis; }
.strip.sel { border-color:var(--gold); }
.strip .pan { height:26px; }
.strip .pan::-webkit-slider-thumb { width:14px; height:20px; margin-top:-7px; border-width:2px; }
.strip .pan::-moz-range-thumb { width:12px; height:18px; border-width:2px; }
.strip .pan::-webkit-slider-runnable-track { height:6px; }
.fz { display:flex; gap:5px; height:260px; justify-content:center; }
.vmeter { width:6px; background:var(--s3); border-radius:3px; position:relative; overflow:hidden; }
.vmeter b { position:absolute; left:0; right:0; bottom:0; height:0; background:var(--green); transition:height .08s linear; }
.fader { position:relative; width:44px; touch-action:none; cursor:ns-resize; }
.fader .slot { position:absolute; left:50%; top:12px; bottom:12px; width:6px; margin-left:-3px; background:#0c0d0f; border-radius:3px; }
.fader .zero { position:absolute; left:4px; right:4px; height:1px; background:var(--t3); }
.fader .cap { position:absolute; left:2px; right:2px; height:26px; margin-top:-13px; border-radius:6px; background:linear-gradient(#e9ebef,#b9bdc6); border:1px solid #0008; box-shadow:0 2px 4px #0008; }
.fader .cap::after { content:""; position:absolute; left:6px; right:6px; top:12px; height:2px; background:#222; }
.fader.send .cap { background:linear-gradient(#f1d79a,#c79c43); }
.strip .db { text-align:center; }
.strip .btn2 { display:grid; grid-template-columns:1fr; gap:4px; }
.strip .btn2 button { padding:7px 2px; font-size:12px; }
.strip .tag { font-size:10px; text-align:center; color:var(--t3); }
[data-by] { position:relative; }
.marked::after { content:attr(data-mark); position:absolute; left:50%; top:-6px; transform:translateX(-50%); background:var(--blue); color:#fff; font-size:10px; font-weight:700; border-radius:8px; padding:1px 6px; white-space:nowrap; z-index:3; pointer-events:none; }
/* Controls on the channel page */
.ctl { display:grid; grid-template-columns:86px 1fr 76px; align-items:center; gap:8px; }
.ctl label { color:var(--t2); font-size:13px; }
.ctl .v { font:600 12px ui-monospace,Consolas,monospace; color:var(--t1); text-align:right; }
.sw { display:inline-flex; align-items:center; gap:8px; }
.band { border-top:1px solid var(--line); padding-top:8px; margin-top:8px; }
.band .bh { display:flex; align-items:center; gap:8px; font-size:12px; color:var(--t2); margin-bottom:2px; }
.eqwrap { position:relative; margin-bottom:8px; }
svg.eqg { width:100%; height:260px; background:#0e0f12; border-radius:8px; display:block; touch-action:none; user-select:none; -webkit-user-select:none; cursor:pointer; }
svg.eqg text { font:10px ui-monospace,Consolas,monospace; pointer-events:none; }
svg.eqg .eqlab { fill:#6c6f77; }
svg.eqg .eqnum { font-weight:700; font-size:12px; fill:#0e0f12; }
svg.eqg .eqhl { font-weight:700; font-size:10px; }
svg.eqg .eqread { font-size:12.5px; font-weight:600; fill:#d1a54b; }
.eqchips { margin-bottom:4px; }
.eqchips .chip { padding:6px 10px; font-size:12px; }
.eqchips .chip.dim { opacity:.55; }
.list { display:flex; flex-direction:column; gap:6px; }
.item { display:flex; align-items:center; gap:10px; padding:10px 12px; background:var(--s2); border:1px solid var(--line); border-radius:10px; }
.item .t { flex:1; min-width:0; }
.item .t b { display:block; overflow:hidden; white-space:nowrap; text-overflow:ellipsis; }
.item.cur { border-color:var(--gold); }
table.grid { border-collapse:separate; border-spacing:0 4px; width:100%; }
table.grid th { font-size:11px; color:var(--t3); font-weight:700; text-transform:uppercase; letter-spacing:.06em; text-align:center; padding:4px; }
table.grid th:first-child { text-align:left; }
table.grid td { padding:2px 4px; text-align:center; }
table.grid td:first-child { text-align:left; }
table.grid td button { min-width:64px; }
.big { font-size:42px; font-weight:800; font-variant-numeric:tabular-nums; }
.recdot { width:14px; height:14px; border-radius:50%; background:var(--t3); display:inline-block; }
.recdot.live { background:var(--red); animation:blink 1s infinite; }
@keyframes blink { 50% { opacity:.3; } }
.overlay { position:fixed; inset:0; background:#000a; display:none; align-items:center; justify-content:center; z-index:20; padding:20px; }
.overlay.show { display:flex; }
.sheet { background:var(--s1); border:1px solid var(--line); border-radius:14px; padding:18px; max-width:440px; width:100%; }
.sheet p { margin:0 0 14px; font-size:16px; }
.toast { position:fixed; left:50%; bottom:20px; transform:translateX(-50%); background:var(--s3); border:1px solid var(--line); border-radius:10px; padding:10px 14px; font-weight:600; display:none; z-index:15; max-width:90%; }
.toast.show { display:block; }
.toast.bad { background:var(--red); border-color:var(--red); }
.offline-bar { position:fixed; left:0; right:0; bottom:0; background:var(--red); color:#fff; text-align:center; padding:10px; font-weight:700; display:none; z-index:12; }
body.offline .offline-bar { display:block; }
body.offline main { pointer-events:none; opacity:.55; }
@media (max-width:620px) { .row { grid-template-columns:1fr 54px auto; } .row .name { grid-column:1 / -1; } .fz { height:200px; } .strip { width:74px; } svg.eqg { height:220px; } }
</style>
</head>
<body>
<header><span class="dot" title="Link to the sound PC"></span><span class="brand">NEX-AUDIO</span><span class="title" id="title">Remote</span><span class="who" id="who" hidden></span><button class="small" id="back" hidden>Sign out</button></header>
<nav id="nav" hidden></nav>
<main id="app"></main>
<div class="overlay" id="ask"><div class="sheet"><p id="askText"></p><div class="bar"><span class="sp"></span><button id="askNo">Cancel</button><button class="gold" id="askYes">Yes, do it</button></div></div></div>
<div class="toast" id="toast"></div>
<div class="offline-bar">Lost the link to the sound PC. Nothing on the desk has changed. Trying again…</div>
<script>
"use strict";
const $ = id => document.getElementById(id);
const app = $("app"), title = $("title"), back = $("back"), nav = $("nav"), who = $("who");
let ws, hello = null, state = null, view = "mixer", bank = "ch1", sendBus = null, focus = null, tape = null;
let binds = [], busy = {}, timers = {}, marks = {}, drag = null, pending = null, structure = "";
const FLOOR = -90;
const PERMS = () => (hello && hello.perms) || [];
const can = p => PERMS().includes(p);
const desk = () => hello && (hello.role === "engineer" || hello.role === "administrator");

// ---- Small helpers ----------------------------------------------------------------------------------
// The same fader law as the X32 and NEX-Audio's own faders.
function toPos(db) { if (db >= 10) return 1; if (db >= -10) return (db + 30) / 40; if (db >= -30) return (db + 50) / 80; if (db >= -60) return (db + 70) / 160; if (db > -90) return (db + 90) / 480; return 0; }
function toDb(p) { if (p >= .5) return p * 40 - 30; if (p >= .25) return p * 80 - 50; if (p >= .0625) return p * 160 - 70; if (p > 0) return p * 480 - 90; return FLOOR; }
function dbText(db) { return db <= FLOOR + .5 ? "−∞" : (db > 0 ? "+" : "") + db.toFixed(1); }
function el(tag, attrs, ...kids) { const e = document.createElement(tag); for (const k in attrs || {}) { const v = attrs[k]; if (v === undefined || v === null || v === false) continue; if (k === "on") for (const ev in v) e.addEventListener(ev, v[ev]); else if (k === "text") e.textContent = v; else e.setAttribute(k, v); } kids.forEach(c => c !== null && c !== undefined && e.append(c)); return e; }
function icon(d) { const ns = "http://www.w3.org/2000/svg"; const svg = document.createElementNS(ns, "svg"); svg.setAttribute("viewBox", "0 0 24 24"); svg.setAttribute("class", "ic"); const p = document.createElementNS(ns, "path"); p.setAttribute("d", d); svg.append(p); return svg; }
// Nothing is sent while the link is down, so a dropped link can never change a value later.
function send(o) { if (ws && ws.readyState === 1) { ws.send(JSON.stringify(o)); return true; } return false; }
function set(path, value) { send({ t: "set", path, value }); }
function setSoon(path, value) { hold(path); clearTimeout(timers[path]); timers[path] = setTimeout(() => set(path, value), 35); }
function hold(path) { busy[path] = Date.now() + 700; }
const isBusy = path => busy[path] > Date.now();
function bind(fn) { binds.push(fn); fn(); }
function toast(text, bad) { const t = $("toast"); t.textContent = text; t.className = "toast show" + (bad ? " bad" : ""); clearTimeout(timers.toast); timers.toast = setTimeout(() => t.className = "toast", 2600); }
function fmt(v, unit) {
  if (unit === "Hz") return v >= 1000 ? (v / 1000).toFixed(v >= 10000 ? 1 : 2) + " kHz" : Math.round(v) + " Hz";
  if (unit === "dB") return (v > 0 ? "+" : "") + v.toFixed(1) + " dB";
  if (unit === "ms") return v >= 1000 ? (v / 1000).toFixed(2) + " s" : (v < 10 ? v.toFixed(1) : Math.round(v)) + " ms";
  if (unit === ":1") return v.toFixed(1) + ":1";
  if (unit === "%") return Math.round(v) + "%";
  if (unit === "pan") return Math.abs(v) < .02 ? "C" : (v < 0 ? "L" : "R") + Math.round(Math.abs(v) * 100);
  return (Math.round(v * 100) / 100) + (unit ? " " + unit : "");
}
function deviceId() { try { let d = localStorage.getItem("nexaudio.device"); if (!d) { d = Math.random().toString(36).slice(2, 12) + Date.now().toString(36); localStorage.setItem("nexaudio.device", d); } return d; } catch (e) { return ""; } }
function deviceName() {
  try { const n = localStorage.getItem("nexaudio.name"); if (n) return n; } catch (e) { }
  const u = navigator.userAgent;
  if (/iPad|Macintosh/.test(u) && navigator.maxTouchPoints > 1) return "iPad"; if (/iPhone/.test(u)) return "iPhone";
  if (/Android/.test(u)) return /Mobile/.test(u) ? "Android phone" : "Android tablet"; if (/Windows/.test(u)) return "Windows PC"; if (/Mac/.test(u)) return "Mac"; return "Browser";
}

// ---- The link ----------------------------------------------------------------------------------------
function connect() {
  ws = new WebSocket((location.protocol === "https:" ? "wss://" : "ws://") + location.host + "/ws");
  ws.onopen = () => {
    document.body.classList.remove("offline");
    send({ t: "hi", device: deviceId(), name: deviceName() });
    const saved = localStorage.getItem("nexaudio.mix"); if (saved) send({ t: "pick", mix: saved });
    if (focus || sendBus) send({ t: "focus", strip: focus, bus: sendBus });
  };
  ws.onclose = () => {
    // Whatever was being moved stops where it is; nothing waits to be sent.
    document.body.classList.add("offline"); drag = null; pending = null; $("ask").classList.remove("show");
    Object.keys(timers).forEach(k => k !== "toast" && clearTimeout(timers[k]));
    setTimeout(connect, 1500);
  };
  ws.onmessage = e => {
    const m = JSON.parse(e.data);
    if (m.t === "hello") { hello = m; if (m.role === "none" || (m.role === "musician" && !m.mix)) { state = null; structure = ""; start(); } else header(); }
    else if (m.t === "state") onState(m);
    else if (m.t === "meters") meters(m);
    else if (m.t === "error") { const x = $("err"); if (x) x.textContent = m.text; else toast(m.text, true); }
    else if (m.t === "confirm") ask(m.text, m.then);
    else if (m.t === "touch") { marks[m.path] = { by: m.by + " is moving this", until: Date.now() + 1500 }; paintMarks(); }
    else if (m.t === "blocked") { document.body.classList.remove("offline"); ws.onclose = null; app.innerHTML = ""; nav.hidden = true; app.append(el("div", { class: "card" }, el("b", { text: m.text }), el("p", { class: "note", text: "Ask the engineer at the sound PC if this is a mistake." }))); }
  };
}

function ask(text, then) {
  pending = then; $("askText").textContent = text; $("ask").classList.add("show");
}
$("askNo").onclick = () => { pending = null; $("ask").classList.remove("show"); refresh(); };
$("askYes").onclick = () => { const p = pending; pending = null; $("ask").classList.remove("show"); if (p) send(p); };

function paintMarks() {
  const now = Date.now();
  document.querySelectorAll("[data-by]").forEach(x => { const k = marks[x.dataset.by]; if (k && k.until > now) { x.classList.add("marked"); x.setAttribute("data-mark", k.by); } else x.classList.remove("marked"); });
}
setInterval(paintMarks, 400);

// ---- Sign-in -----------------------------------------------------------------------------------------
function start() {
  title.textContent = "Remote"; back.hidden = true; nav.hidden = true; who.hidden = true; app.className = "narrow"; app.innerHTML = "";
  if (hello.mixes.length) {
    app.append(el("h2", { text: hello.role === "musician" ? "Hello " + hello.user + ": pick your mix" : "Your monitor mix" }));
    const grid = el("div", { class: "pick" });
    hello.mixes.forEach(x => grid.append(el("button", { text: x.name, on: { click: () => { if (hello.role !== "musician") localStorage.setItem("nexaudio.mix", x.id); send({ t: "pick", mix: x.id }); } } })));
    app.append(grid, el("p", { class: "note", text: "Pick the wedge or in-ear mix you are on. You can turn up what you need in it. Nothing you do here changes what the room hears." }));
  } else app.append(el("p", { class: "note", text: "The engineer has not put any monitor mixes on the remote yet (NEX-Audio, Remote tab)." }));
  if (hello.engineer && hello.role === "none") {
    app.append(el("h2", { text: "Sign in with your PIN" }));
    const pin = el("input", { type: "tel", inputmode: "numeric", maxlength: "8", placeholder: "PIN", autocomplete: "off", class: "pin" });
    const name = el("input", { type: "text", maxlength: "40", placeholder: deviceName(), value: localStorage.getItem("nexaudio.name") || "" });
    pin.addEventListener("keydown", e => { if (e.key === "Enter") go(); });
    const go = () => { localStorage.removeItem("nexaudio.mix"); if (name.value.trim()) localStorage.setItem("nexaudio.name", name.value.trim()); else localStorage.removeItem("nexaudio.name"); send({ t: "hi", device: deviceId(), name: deviceName() }); send({ t: "pin", pin: pin.value }); pin.value = ""; };
    app.append(el("div", { class: "card" },
      el("div", { class: "bar" }, pin, el("button", { class: "gold", text: "Sign in", on: { click: go } })),
      el("div", { class: "err", id: "err" }),
      el("div", { class: "bar", style: "margin-top:8px" }, el("span", { class: "faint", text: "This tablet's name" }), name),
      el("p", { class: "faint", text: "Engineers and administrators get the desk; musicians with a PIN get their own mix. The sound PC decides what each person may change." })));
  }
  if (hello.role === "musician") back.hidden = false;
}

back.onclick = () => { localStorage.removeItem("nexaudio.mix"); send({ t: "leave" }); };

function header() {
  back.hidden = false;
  if (desk()) { who.hidden = false; who.textContent = (hello.user || "Engineer") + " · " + (hello.role === "administrator" ? "Administrator" : "Engineer"); }
  else who.hidden = true;
}

// ---- State ------------------------------------------------------------------------------------------
function onState(m) {
  const prev = state; state = m;
  const key = [m.role, m.mix, m.strips.map(s => s.id + s.name + s.colour + (s.send !== undefined)).join(","), view, bank, m.sendsTo,
    m.detail ? m.detail.id + m.detail.inserts.map(i => i.id + i.name).join() + m.detail.sendList.map(s => s.bus).join() + m.detail.groupList.length + m.detail.eq.bands.length : "",
    (m.buses || []).map(b => b.id + b.name).join(), JSON.stringify([m.scenes, m.snapshots, m.cues]), JSON.stringify(m.devices || []), m.mono, PERMS().join()].join("|");
  if (key !== structure || !prev) { structure = key; render(); } else refresh();
}
function refresh() { binds.forEach(f => f()); }

function render() {
  binds = []; app.innerHTML = "";
  header();
  if (!state) return;
  if (state.role === "musician") { app.className = "narrow"; nav.hidden = true; musician(); return; }
  app.className = "";
  tabs();
  ({ mixer, channel, sends, routing, scenes, record, devices }[view] || mixer)();
  paintMarks();
}

function tabs() {
  const list = [["mixer", "Mixer"], ["channel", "Channel"]];
  if (can("sends")) list.push(["sends", "Sends"]);
  if (can("routing")) list.push(["routing", "Routing"]);
  if (can("scenes")) list.push(["scenes", "Scenes & cues"]);
  if (can("recording")) list.push(["record", "Record"]);
  if (hello.role === "administrator") list.push(["devices", "Tablets"]);
  if (!list.some(x => x[0] === view)) view = "mixer";
  nav.hidden = false; nav.innerHTML = "";
  list.forEach(([k, t]) => nav.append(el("button", { class: view === k ? "sel" : "", text: t, on: { click: () => go(k) } })));
  title.textContent = { mixer: "Mixer", channel: "Channel", sends: "Sends on faders", routing: "Routing", scenes: "Scenes & cues", record: "Recorder", devices: "Tablets and phones" }[view];
}
function go(k) { view = k; if (k === "channel" && !focus && state.strips.length) pickStrip(state.strips[0].id); else render(); }
function pickStrip(id) { focus = id; send({ t: "focus", strip: focus, bus: sendBus }); view = "channel"; structure = ""; render(); }
const findStrip = id => state && state.strips.find(x => x.id === id);

// ---- Musician's mix (phones) ---------------------------------------------------------------------------
function musician() {
  title.textContent = state.mixName;
  app.append(el("div", { class: "card master" }, row({ id: state.mix, name: "My mix overall", level: state.master, on: true, master: true })));
  app.append(el("h2", { text: "What is in my mix" }));
  const list = el("div", { class: "card" });
  state.strips.forEach(s => list.append(row(s)));
  app.append(list, el("div", { class: "err", id: "err" }));
}

function row(s) {
  const path = s.master ? s.id + ".fader" : s.id + ".send." + state.mix + ".level";
  const range = el("input", { type: "range", min: "0", max: "1000", step: "1" });
  const db = el("span", { class: "db" }), meter = el("b");
  range.addEventListener("pointerdown", () => hold(path));
  range.addEventListener("input", () => { const v = Math.round(toDb(range.value / 1000) * 10) / 10; db.textContent = dbText(v); setSoon(path, v); });
  const btns = el("div", { class: "btns" });
  let b = null;
  if (!s.master) { const onPath = s.id + ".send." + state.mix + ".on"; b = el("button"); b.onclick = () => { const cur = findStrip(s.id); set(onPath, !(cur && cur.on)); }; btns.append(b); }
  const r = el("div", { class: "row", "data-id": s.id }, el("div", { class: "name" }, el("i", { style: s.colour ? "background:" + s.colour : null }), s.icon ? icon(s.icon) : null, el("span", { text: s.name })),
    el("div", { class: "track" }, range, el("div", { class: "hmeter" }, meter)), db, btns);
  bind(() => {
    const cur = s.master ? { level: state.master, on: true } : findStrip(s.id); if (!cur) return;
    if (!isBusy(path)) { range.value = Math.round(toPos(cur.level) * 1000); db.textContent = dbText(cur.level); }
    if (b) { b.textContent = cur.on ? "ON" : "OFF"; b.className = cur.on ? "on" : ""; }
  });
  return r;
}

// ---- Tablet: faders ------------------------------------------------------------------------------------
/** A fader that moves by how far the finger moves (it never jumps to where it was touched). */
function vfader(path, get, cls) {
  const f = el("div", { class: "fader " + (cls || ""), "data-by": path }, el("div", { class: "slot" }), el("div", { class: "zero" }), el("div", { class: "cap" }));
  const cap = f.querySelector(".cap"), zero = f.querySelector(".zero");
  const place = (pos) => { const h = f.clientHeight - 24; cap.style.top = (12 + (1 - pos) * h) + "px"; zero.style.top = (12 + (1 - toPos(0)) * h) + "px"; };
  let pos = 0, onDb = null;
  f.addEventListener("pointerdown", e => { if (!can("faders") && !(cls === "send" && can("sends"))) return; f.setPointerCapture(e.pointerId); drag = { id: e.pointerId, y: e.clientY, pos, path }; hold(path); e.preventDefault(); });
  f.addEventListener("pointermove", e => {
    if (!drag || drag.id !== e.pointerId || drag.path !== path) return;
    const h = f.clientHeight - 24; const fine = e.shiftKey ? .25 : 1;
    pos = Math.max(0, Math.min(1, drag.pos + (drag.y - e.clientY) / h * fine)); place(pos);
    const v = Math.round(toDb(pos) * 10) / 10; if (onDb) onDb(v); setSoon(path, v);
  });
  const end = e => { if (drag && drag.id === e.pointerId) drag = null; };
  f.addEventListener("pointerup", end); f.addEventListener("pointercancel", end); f.addEventListener("lostpointercapture", end);
  f.addEventListener("dblclick", () => { if (can("faders")) set(path, 0); });
  bind(() => { if (!isBusy(path)) { pos = toPos(get()); requestAnimationFrame(() => place(pos)); if (onDb) onDb(get()); } });
  f.showDb = fn => { onDb = fn; fn(get()); };
  return f;
}

function stripView(s, mode) {
  const sendMode = mode === "sends";
  const path = sendMode ? s.id + ".send." + state.sendsTo + ".level" : s.id + ".fader";
  const onPath = sendMode ? s.id + ".send." + state.sendsTo + ".on" : s.id + ".mute";
  const cur = () => findStrip(s.id) || s;
  const meter = el("b");
  const db = el("div", { class: "db" });
  const fader = vfader(path, () => sendMode ? cur().send : cur().level, sendMode ? "send" : "");
  fader.showDb(v => { if (!isBusy(path) || drag) db.textContent = dbText(v); });
  const top = el("div", { class: "top", style: s.colour ? "border-top-color:" + s.colour : null, on: { click: () => pickStrip(s.id) } },
    el("div", { class: "num" }, s.icon ? icon(s.icon) : null, el("span", { text: s.kind === "channel" ? String(s.number) : s.kind.toUpperCase() })),
    el("div", { class: "nm", text: s.name }));
  const pan = el("input", { type: "range", min: "-100", max: "100", step: "1", class: "pan", "data-by": s.id + ".pan" });
  pan.addEventListener("pointerdown", () => hold(s.id + ".pan"));
  pan.addEventListener("input", () => setSoon(s.id + ".pan", pan.value / 100));
  pan.addEventListener("dblclick", () => set(s.id + ".pan", 0));
  if (!can("faders") || sendMode) pan.disabled = true;
  const mute = el("button", { "data-by": onPath, on: { click: () => { const c = cur(); if (sendMode) set(onPath, !c.sendOn); else set(onPath, c.on); } } });
  const solo = el("button", { text: "SOLO", on: { click: () => set(s.id + ".solo", !cur().solo) } });
  if (!can("faders")) { solo.disabled = true; if (!sendMode) mute.disabled = true; }
  const box = el("div", { class: "strip" + (focus === s.id ? " sel" : ""), "data-id": s.id }, top, sendMode ? el("div", { class: "tag", text: "send" }) : pan,
    el("div", { class: "fz" }, el("div", { class: "vmeter" }, meter), fader), db, el("div", { class: "btn2" }, mute, sendMode ? null : solo));
  bind(() => {
    const c = cur();
    if (!isBusy(s.id + ".pan")) pan.value = Math.round((c.pan || 0) * 100);
    if (sendMode) { mute.textContent = c.sendOn ? "ON" : "OFF"; mute.className = c.sendOn ? "on" : ""; }
    else { mute.textContent = c.hard ? "DEAD" : c.on ? "MUTE" : "MUTED"; mute.className = c.on && !c.hard ? "" : "off"; solo.className = c.solo ? "solo" : ""; }
  });
  return box;
}

const BANKS = [["ch1", "Ch 1–16", s => s.kind === "channel" && s.number <= 16], ["ch17", "Ch 17–32", s => s.kind === "channel" && s.number > 16],
  ["fx", "Effects", s => s.kind === "fx"], ["groups", "Subgroups", s => s.kind === "group"], ["buses", "Mixes & matrix", s => s.kind === "mix" || s.kind === "matrix"],
  ["main", "Main", s => ["main", "centre", "mono", "stream"].includes(s.kind)]];

function bankBar(onPick, only) {
  const bar = el("div", { class: "bar", style: "margin-bottom:10px" });
  BANKS.filter(b => state.strips.some(b[2]) && (!only || only(b[0]))).forEach(b => bar.append(el("button", { class: "chip" + (bank === b[0] ? " sel" : ""), text: b[1], on: { click: () => { bank = b[0]; onPick(); } } })));
  return bar;
}

function mixer() {
  const bar = bankBar(() => render());
  if (can("scenes") && state.next) { bar.append(el("span", { class: "sp" }), el("button", { class: "gold", text: "GO  " + state.next, on: { click: () => send({ t: "go" }) } })); }
  app.append(bar);
  const b = BANKS.find(x => x[0] === bank) || BANKS[0];
  const row = el("div", { class: "bank" });
  state.strips.filter(b[2]).forEach(s => row.append(stripView(s, "mixer")));
  app.append(row);
  if (!can("faders")) app.append(el("p", { class: "note", text: "You can see the faders but not move them. The sound PC decides what each person may change." }));
}

function sends() {
  const buses = (state.buses || []).filter(b => b.kind !== "group");
  const bar = el("div", { class: "bar", style: "margin-bottom:10px" });
  buses.forEach(b => bar.append(el("button", { class: "chip" + (state.sendsTo === b.id ? " sel" : ""), style: b.colour ? "border-left:4px solid " + b.colour : null, text: b.name, on: { click: () => { sendBus = b.id; send({ t: "focus", strip: focus, bus: sendBus }); } } })));
  app.append(el("h2", { text: "Which mix" }), bar);
  if (!state.sendsTo) { app.append(el("p", { class: "note", text: buses.length ? "Pick a mix, effect or matrix: the faders then set how much of each channel goes into it." : "There are no mixes, effects or matrices yet." })); return; }
  app.append(bankBar(() => render(), k => k !== "main"));
  const b = BANKS.find(x => x[0] === bank) || BANKS[0];
  const row = el("div", { class: "bank" });
  state.strips.filter(s => b[2](s) && s.send !== undefined).forEach(s => row.append(stripView(s, "sends")));
  const target = findStrip(state.sendsTo);
  if (target) row.append(el("div", { style: "width:12px" }), stripView(target, "mixer"));
  app.append(row);
}

// ---- Tablet: channel page ------------------------------------------------------------------------------
function ctl(label, path, get, min, max, unit, opt) {
  opt = opt || {};
  const log = !!opt.log, step = opt.step || 0;
  const toR = v => log ? Math.log(v / min) / Math.log(max / min) : (v - min) / (max - min);
  const fromR = r => { let v = log ? min * Math.pow(max / min, r) : min + r * (max - min); if (step) v = Math.round(v / step) * step; return Math.round(v * 100) / 100; };
  const r = el("input", { type: "range", min: "0", max: "1000", step: "1" });
  const v = el("span", { class: "v" });
  r.addEventListener("pointerdown", () => hold(path));
  r.addEventListener("input", () => { const x = fromR(r.value / 1000); v.textContent = fmt(x, unit); setSoon(path, x); });
  if (opt.reset !== undefined) r.addEventListener("dblclick", () => set(path, opt.reset));
  if (opt.disabled) r.disabled = true;
  bind(() => { const x = get(); if (x === undefined || x === null) return; if (!isBusy(path)) { r.value = Math.round(Math.max(0, Math.min(1, toR(x))) * 1000); v.textContent = fmt(x, unit); } });
  return el("div", { class: "ctl", "data-by": path }, el("label", { text: label }), r, v);
}
function toggle(text, path, get, opt) {
  opt = opt || {};
  const b = el("button", { class: "small", "data-by": path, on: { click: () => set(path, opt.invert ? get() : !get()) } });
  if (opt.disabled) b.disabled = true;
  bind(() => { const on = opt.invert ? !get() : get(); b.textContent = (opt.label ? opt.label(on) : text); b.className = "small" + (on ? opt.bad ? " off" : " on" : ""); });
  return b;
}
function card(titleText, right, ...kids) { return el("div", { class: "card" }, el("h3", {}, el("span", { text: titleText }), el("span", { class: "sp" }), right), ...kids); }

function channel() {
  const d = state.detail;
  const pick = el("select", { on: { change: () => pickStrip(pick.value) } });
  state.strips.forEach(s => pick.append(el("option", { value: s.id, text: (s.kind === "channel" ? s.number + " " : "") + s.name })));
  pick.value = focus || "";
  const idx = state.strips.findIndex(s => s.id === focus);
  const prev = el("button", { text: "‹", on: { click: () => idx > 0 && pickStrip(state.strips[idx - 1].id) } });
  const next = el("button", { text: "›", on: { click: () => idx < state.strips.length - 1 && pickStrip(state.strips[idx + 1].id) } });
  app.append(el("div", { class: "bar", style: "margin-bottom:12px" }, prev, pick, next));
  if (!d || d.id !== focus) { app.append(el("p", { class: "note", text: "Loading…" })); return; }
  const P = can("processing"), id = d.id, D = () => state.detail || d;
  const isCh = d.kind === "Channel" || d.kind === "channel";
  const cards = el("div", { class: "cards" });
  // Fader and meter beside the settings.
  const s = findStrip(id);
  if (s) cards.append(el("div", { class: "card", style: "display:flex; gap:14px; align-items:flex-start" }, stripView(s, "mixer"),
    el("div", { style: "flex:1" }, el("h3", { text: d.label }), el("p", { class: "note", text: d.toMain === false ? "Not in the main mix." : "In the main mix." }), el("p", { class: "faint", text: "Double-tap a control to put it back to its usual setting." }))));
  // Input
  if (isCh || d.trim !== undefined) {
    const kids = [ctl("Trim", id + ".trim", () => D().trim, -24, 24, "dB", { reset: 0, disabled: !P, step: .5 })];
    if (isCh) kids.push(ctl("Delay", id + ".delayMs", () => D().delayMs, 0, 100, "ms", { reset: 0, disabled: !P, step: .1 }));
    cards.append(card("Input", toggle("Ø", id + ".invert", () => D().invert, { label: on => on ? "Ø inverted" : "Ø normal", disabled: !P }), ...kids));
  }
  // Filters
  cards.append(card("Filters", null,
    el("div", { class: "bar", style: "margin-bottom:4px" }, toggle("Low cut", id + ".hpf.on", () => D().hpf.on, { disabled: !P }), toggle("High cut", id + ".lpf.on", () => D().lpf.on, { disabled: !P })),
    ctl("Low cut", id + ".hpf.freq", () => D().hpf.freq, 20, 1000, "Hz", { log: true, disabled: !P }),
    ctl("High cut", id + ".lpf.freq", () => D().lpf.freq, 1000, 20000, "Hz", { log: true, disabled: !P })));
  // EQ: shaped right on the graph
  const eqCard = card("EQ", toggle("On", id + ".eq.on", () => D().eq.on, { label: on => on ? "EQ on" : "EQ off", disabled: !P }), eqGraph(D, id, P));
  eqCard.classList.add("wide"); cards.append(eqCard);
  // Gate and compressor
  cards.append(card("Gate", toggle("On", id + ".gate.on", () => D().gate.on, { label: on => on ? "Gate on" : "Gate off", disabled: !P }),
    ctl("Threshold", id + ".gate.threshold", () => D().gate.threshold, -80, 0, "dB", { disabled: !P }),
    ctl("Range", id + ".gate.range", () => D().gate.range, 0, 80, "dB", { disabled: !P }),
    ctl("Release", id + ".gate.release", () => D().gate.release, 10, 2000, "ms", { log: true, disabled: !P })));
  cards.append(card("Compressor", toggle("On", id + ".comp.on", () => D().comp.on, { label: on => on ? "Comp on" : "Comp off", disabled: !P }),
    ctl("Threshold", id + ".comp.threshold", () => D().comp.threshold, -60, 0, "dB", { disabled: !P }),
    ctl("Ratio", id + ".comp.ratio", () => D().comp.ratio, 1, 40, ":1", { log: true, disabled: !P }),
    ctl("Attack", id + ".comp.attack", () => D().comp.attack, .1, 200, "ms", { log: true, disabled: !P }),
    ctl("Release", id + ".comp.release", () => D().comp.release, 10, 2000, "ms", { log: true, disabled: !P }),
    ctl("Make-up", id + ".comp.makeup", () => D().comp.makeup, -12, 24, "dB", { reset: 0, disabled: !P, step: .5 })));
  // Inserts
  if (d.inserts.length) {
    const E = can("effects");
    const ins = card("Inserts and effect", null);
    d.inserts.forEach((x, i) => {
      const ip = id + ".rack." + x.id;
      ins.append(el("div", { class: "band" }, el("div", { class: "bh" }, el("b", { text: x.name }), el("span", { style: "flex:1" }),
        x.plugin ? el("span", { class: "faint", text: "plugin: settings on the PC" }) : null,
        toggle("bypass", ip + ".bypass", () => (D().inserts[i] || x).bypass, { label: on => on ? "Bypassed" : "Active", bad: true, disabled: !E })),
        ...x.params.slice(0, 8).map((p, j) => ctl(p.label, ip + ".p." + p.key, () => ((D().inserts[i] || x).params[j] || p).value, p.min, p.max, p.unit, { log: p.log && p.min > 0, step: p.step, disabled: !E }))));
    });
    cards.append(ins);
  }
  // Sends
  if (d.sendList.length && can("sends")) {
    const sc = card("Sends", null);
    d.sendList.forEach((x, i) => {
      const sp = id + ".send." + x.bus;
      sc.append(el("div", { class: "bar", style: "margin-top:4px" }, el("span", { class: "faint", style: "width:100%", text: x.name }), ),
        el("div", { class: "ctl" }, toggle("on", sp + ".on", () => (D().sendList[i] || x).on, { label: on => on ? "on" : "off" }),
          faderLine(sp + ".level", () => (D().sendList[i] || x).level)));
    });
    cards.append(sc);
  }
  // Routing
  if (can("routing") && d.kind !== "Main" && d.kind !== "main") {
    const rc = card("Routing", null, el("p", { class: "faint", text: "Each change here asks to confirm, because it moves sound somewhere else." }));
    const bar = el("div", { class: "bar" });
    if (!["Mix", "Matrix", "mix", "matrix"].includes(d.kind) || true) bar.append(toggle("Main", id + ".toMain", () => D().toMain, { label: on => on ? "To main: on" : "To main: off" }));
    if (state.mono) bar.append(toggle("Mono", id + ".toMono", () => D().toMono, { label: on => on ? "To mono / sub: on" : "To mono / sub: off" }));
    rc.append(bar);
    if (state.mono) rc.append(faderLine(id + ".monoLevel", () => D().monoLevel, "Mono level"));
    if (d.groupList.length) { const g = el("div", { class: "bar", style: "margin-top:8px" }); d.groupList.forEach((x, i) => g.append(toggle(x.name, id + ".group." + x.id, () => (D().groupList[i] || x).on, { label: on => x.name + (on ? ": in" : ": out") }))); rc.append(el("div", { class: "faint", text: "Subgroups" }), g); }
    if (isCh) {
      const src = el("select", { on: { change: () => set(id + ".sourceChannel", +src.value) } });
      src.append(el("option", { value: "0", text: "Its own input (card " + d.input + ")" }));
      state.strips.filter(x => x.kind === "channel" && x.id !== id).forEach(x => src.append(el("option", { value: String(x.number), text: "Channel " + x.number + " " + x.name })));
      bind(() => { if (!$("ask").classList.contains("show")) src.value = String(D().sourceChannel || 0); });
      rc.append(el("div", { class: "bar", style: "margin-top:10px" }, el("span", { class: "faint", text: "Source" }), src));
    }
    cards.append(rc);
  }
  // Drum trigger
  if (isCh && can("triggers") && d.trigger && d.trigger.ready) {
    cards.append(card("Drum trigger", toggle("On", id + ".trigger.on", () => D().trigger.on, { label: on => on ? "Trigger on" : "Trigger off" }),
      ctl("Sensitivity", id + ".trigger.threshold", () => D().trigger.threshold, -60, 0, "dB"),
      ctl("Level", id + ".trigger.level", () => D().trigger.level, -24, 12, "dB", { reset: 0, step: .5 }),
      ctl("Blend", id + ".trigger.blend", () => D().trigger.blend, 0, 100, "%"),
      el("p", { class: "faint", text: "Samples are loaded on the sound PC." })));
  }
  app.append(cards);
}

function faderLine(path, get, label) {
  const r = el("input", { type: "range", min: "0", max: "1000", step: "1" });
  const v = el("span", { class: "v" });
  r.addEventListener("pointerdown", () => hold(path));
  r.addEventListener("input", () => { const x = Math.round(toDb(r.value / 1000) * 10) / 10; v.textContent = dbText(x); setSoon(path, x); });
  bind(() => { if (!isBusy(path)) { r.value = Math.round(toPos(get()) * 1000); v.textContent = dbText(get()); } });
  const box = el("div", { class: label ? "ctl" : "", style: label ? null : "display:contents", "data-by": path });
  if (label) box.append(el("label", { text: label }));
  box.append(r, v);
  return box;
}

/** The EQ graph you can play with: drag a band's dot to move it (left and right for frequency, up and down for boost
 *  or cut), pinch or use the wheel to make it wider or narrower, double-tap a dot to put it back to flat. The low and
 *  high cut handles slide along the bottom. Drawn with the same filter maths as the sound PC, so it is the real shape. */
const eqSel = {};
function eqGraph(D, id, P) {
  const ns = "http://www.w3.org/2000/svg", SR = 48000, RANGE = 18;
  const mk = (tag, a) => { const e = document.createElementNS(ns, tag); for (const k in a || {}) e.setAttribute(k, a[k]); return e; };
  const svg = mk("svg", { class: "eqg" });
  const grid = mk("g"), area = mk("path", { fill: "#d1a54b22", stroke: "none" }), curve = mk("path", { fill: "none", stroke: "#d1a54b", "stroke-width": "2.5", "stroke-linejoin": "round" });
  const handles = mk("g"), dots = mk("g"), read = mk("text", { class: "eqread", "text-anchor": "end" });
  svg.append(grid, area, curve, handles, dots, read);
  const ov = {};
  const val = (path, real) => { const o = ov[path]; return o && Date.now() - o.t < 700 ? o.v : real; };
  let settle = 0;
  // The sliders under the graph wait while a value is moving, then catch up once it rests.
  const put = (path, v) => { ov[path] = { v, t: Date.now() }; setSoon(path, v); clearTimeout(settle); settle = setTimeout(refresh, 760); };
  const hasGain = s => s === "Peak" || s === "LowShelf" || s === "HighShelf";
  const band = i => { const b = D().eq.bands[i], p = id + ".eq." + i; return { shape: b.shape, on: val(p + ".on", b.on), freq: val(p + ".freq", b.freq), gain: val(p + ".gain", b.gain), q: val(p + ".q", b.q) }; };
  const pass = k => { const f = D()[k], p = id + "." + k; return { on: f.on, freq: val(p + ".freq", f.freq), slope: f.slope || 12 }; };
  if (eqSel[id] === undefined || eqSel[id] >= D().eq.bands.length) eqSel[id] = 0;
  let W = 600, H = 220;
  const xOf = f => W * Math.log(f / 20) / Math.log(1000), fAt = x => 20 * Math.pow(1000, Math.max(0, Math.min(1, x / W)));
  const yOf = db => H / 2 - db / RANGE * (H / 2 - 16), dbAt = y => (H / 2 - y) / (H / 2 - 16) * RANGE;

  // The cookbook biquad (the same as the sound PC's Biquad.Make) and its gain at a frequency.
  function coef(shape, f, q, g) {
    f = Math.max(5, Math.min(SR * .49, f)); q = Math.max(.05, Math.min(40, q));
    const w0 = 2 * Math.PI * f / SR, c = Math.cos(w0), s = Math.sin(w0), al = s / (2 * q), A = Math.pow(10, g / 40);
    let b0, b1, b2, a0, a1, a2, sq;
    switch (shape) {
      case "Peak": if (Math.abs(g) < 1e-6) return null; b0 = 1 + al * A; b1 = -2 * c; b2 = 1 - al * A; a0 = 1 + al / A; a1 = -2 * c; a2 = 1 - al / A; break;
      case "LowShelf": if (Math.abs(g) < 1e-6) return null; sq = 2 * Math.sqrt(A) * al;
        b0 = A * ((A + 1) - (A - 1) * c + sq); b1 = 2 * A * ((A - 1) - (A + 1) * c); b2 = A * ((A + 1) - (A - 1) * c - sq);
        a0 = (A + 1) + (A - 1) * c + sq; a1 = -2 * ((A - 1) + (A + 1) * c); a2 = (A + 1) + (A - 1) * c - sq; break;
      case "HighShelf": if (Math.abs(g) < 1e-6) return null; sq = 2 * Math.sqrt(A) * al;
        b0 = A * ((A + 1) + (A - 1) * c + sq); b1 = -2 * A * ((A - 1) + (A + 1) * c); b2 = A * ((A + 1) + (A - 1) * c - sq);
        a0 = (A + 1) - (A - 1) * c + sq; a1 = 2 * ((A - 1) - (A + 1) * c); a2 = (A + 1) - (A - 1) * c - sq; break;
      case "LowPass": b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
      case "HighPass": b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
      case "BandPass": b0 = al; b1 = 0; b2 = -al; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
      case "Notch": b0 = 1; b1 = -2 * c; b2 = 1; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
      case "LowPass1": { const k = Math.tan(Math.PI * f / SR), n = k / (1 + k); return [n, n, 0, (k - 1) / (k + 1), 0]; }
      case "HighPass1": { const k = Math.tan(Math.PI * f / SR), n = 1 / (1 + k); return [n, -n, 0, (k - 1) / (k + 1), 0]; }
      default: return null;
    }
    return [b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0];
  }
  function mag(k, f) {
    if (!k) return 0;
    const w = 2 * Math.PI * f / SR, c1 = Math.cos(w), s1 = -Math.sin(w), c2 = Math.cos(2 * w), s2 = -Math.sin(2 * w);
    const nr = k[0] + k[1] * c1 + k[2] * c2, ni = k[1] * s1 + k[2] * s2, dr = 1 + k[3] * c1 + k[4] * c2, di = k[3] * s1 + k[4] * s2;
    const m = Math.sqrt((nr * nr + ni * ni) / (dr * dr + di * di));
    return m <= 1e-12 ? -240 : 20 * Math.log10(m);
  }
  const BW = { 2: [.70710678], 4: [.54119610, 1.30656296] };
  function sections(onlyBand) {
    const d = D(), list = [];
    if (onlyBand !== undefined) { const b = band(onlyBand); if (b.on) list.push(coef(b.shape, b.freq, b.q, b.gain)); return list; }
    const h = pass("hpf"), l = pass("lpf");
    if (h.on) BW[h.slope >= 24 ? 4 : 2].forEach(q => list.push(coef("HighPass", h.freq, q, 0)));
    if (l.on) BW[l.slope >= 24 ? 4 : 2].forEach(q => list.push(coef("LowPass", l.freq, q, 0)));
    if (d.eq.on) d.eq.bands.forEach((_, i) => { const b = band(i); if (b.on) list.push(coef(b.shape, b.freq, b.q, b.gain)); });
    return list;
  }
  const resp = (list, f) => list.reduce((a, k) => a + mag(k, f), 0);
  const clampDb = db => Math.max(-RANGE - 8, Math.min(RANGE + 8, db));
  const dotOf = i => { const b = band(i); return { x: xOf(Math.max(20, Math.min(20000, b.freq))), y: yOf(hasGain(b.shape) ? Math.max(-RANGE, Math.min(RANGE, b.gain)) : 0) }; };
  const handleOf = k => ({ x: Math.max(17, Math.min(W - 17, xOf(pass(k).freq))), y: H - 34 });
  const fText = f => f >= 1000 ? (f / 1000).toFixed(f >= 10000 ? 1 : 2).replace(/\.?0+$/, "") + " kHz" : Math.round(f) + " Hz";
  const nice = s => s.replace(/([a-z])([A-Z])/g, "$1 $2").replace(/1$/, " (gentle)").toLowerCase();

  function drawGrid() {
    grid.innerHTML = "";
    [50, 100, 200, 500, 1000, 2000, 5000, 10000].forEach(f => {
      const x = xOf(f); grid.append(mk("line", { x1: x, x2: x, y1: 0, y2: H, stroke: "#ffffff14" }));
      const t = mk("text", { x: x + 3, y: H - 4, class: "eqlab" }); t.textContent = f >= 1000 ? f / 1000 + "k" : f; grid.append(t);
    });
    [-12, -6, 6, 12].forEach(db => {
      const y = yOf(db); grid.append(mk("line", { x1: 0, x2: W, y1: y, y2: y, stroke: "#ffffff14" }));
      const t = mk("text", { x: 4, y: y - 3, class: "eqlab" }); t.textContent = (db > 0 ? "+" : "") + db; grid.append(t);
    });
    grid.append(mk("line", { x1: 0, x2: W, y1: yOf(0), y2: yOf(0), stroke: "#ffffff33" }));
  }
  function draw() {
    const r = svg.getBoundingClientRect();
    if (r.width > 0 && (Math.round(r.width) !== W || Math.round(r.height) !== H)) { W = Math.round(r.width); H = Math.round(r.height); svg.setAttribute("viewBox", "0 0 " + W + " " + H); drawGrid(); }
    const d = D(), sel = eqSel[id], all = sections();
    let p = "";
    for (let x = 0; x <= W; x += 2) p += (x ? "L" : "M") + x + " " + yOf(clampDb(resp(all, fAt(x)))).toFixed(1);
    curve.setAttribute("d", p);
    curve.setAttribute("stroke-opacity", d.eq.on ? "1" : ".45");
    // The chosen band on its own, shaded, so it is clear what that band is doing.
    let a = "";
    if (d.eq.on && sel >= 0 && band(sel).on) {
      const one = sections(sel); a = "M0 " + yOf(0);
      for (let x = 0; x <= W; x += 3) a += "L" + x + " " + yOf(clampDb(resp(one, fAt(x)))).toFixed(1);
      a += "L" + W + " " + yOf(0) + "Z";
    }
    area.setAttribute("d", a);
    dots.innerHTML = ""; handles.innerHTML = "";
    ["hpf", "lpf"].forEach(k => {
      const f = pass(k), hp = handleOf(k), g = mk("g", { opacity: f.on ? "1" : ".4" });
      g.append(mk("rect", { x: hp.x - 15, y: hp.y - 10, width: 30, height: 20, rx: 5, fill: drag2 && drag2.k === k ? "#d1a54b" : "#30343c", stroke: "#d1a54b" }));
      const t = mk("text", { x: hp.x, y: hp.y + 4, "text-anchor": "middle", class: "eqhl", fill: drag2 && drag2.k === k ? "#1b1406" : "#eceef2" }); t.textContent = k === "hpf" ? "LC" : "HC";
      g.append(t); handles.append(g);
    });
    d.eq.bands.forEach((_, i) => {
      const b = band(i), pt = dotOf(i), chosen = i === sel, g = mk("g", { opacity: d.eq.on ? "1" : ".5" });
      if (chosen) g.append(mk("circle", { cx: pt.x, cy: pt.y, r: 17, fill: "none", stroke: "#d1a54b", "stroke-width": "2" }));
      g.append(mk("circle", { cx: pt.x, cy: pt.y, r: 12, fill: chosen ? "#d1a54b" : b.on ? "#f2f2f0" : "#55595f", stroke: "#0e0f12", "stroke-width": "1.5" }));
      const t = mk("text", { x: pt.x, y: pt.y + 4.5, "text-anchor": "middle", class: "eqnum" }); t.textContent = i + 1;
      g.append(t); dots.append(g);
    });
    if (sel >= 0) {
      const b = band(sel);
      read.textContent = "Band " + (sel + 1) + "   " + fText(b.freq) + (hasGain(b.shape) ? "   " + (b.gain > 0 ? "+" : "") + b.gain.toFixed(1) + " dB" : "") + "   Q " + (+b.q).toFixed(2) + (b.on ? "" : "   (off)");
      read.setAttribute("x", W - 10); read.setAttribute("y", 20);
    }
  }

  // ---- Touch, pen and mouse ----
  const pts = new Map();
  let drag1 = null, drag2 = null, pinch = null, lastTap = { i: -1, t: 0 };
  const at = e => { const r = svg.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; };
  function hit(p) {
    let best = null, bestD = 30;
    ["hpf", "lpf"].forEach(k => { const h = handleOf(k), dd = Math.hypot(h.x - p.x, h.y - p.y); if (dd < bestD) { bestD = dd; best = { k }; } });
    if (best) return best;
    D().eq.bands.forEach((_, i) => { const o = dotOf(i), dd = Math.hypot(o.x - p.x, o.y - p.y); if (dd < bestD) { bestD = dd; best = { i }; } });
    return best;
  }
  function pick(i) { if (eqSel[id] === i) return; eqSel[id] = i; showPanel(); draw(); }
  function scaleQ(i, k) { const p = id + ".eq." + i + ".q", q = Math.max(.3, Math.min(10, band(i).q * k)); put(p, Math.round(q * 100) / 100); draw(); }
  svg.addEventListener("pointerdown", e => {
    if (!P) return;
    const p = at(e); pts.set(e.pointerId, p); try { svg.setPointerCapture(e.pointerId); } catch (x) { } e.preventDefault();
    if (pts.size === 2 && eqSel[id] >= 0) {
      const [a, b] = [...pts.values()]; drag1 = drag2 = null;
      pinch = { d: Math.max(20, Math.hypot(a.x - b.x, a.y - b.y)), q: band(eqSel[id]).q, i: eqSel[id] }; draw(); return;
    }
    if (pts.size !== 1) return;
    const h = hit(p); if (!h) return;
    if (h.k) { drag2 = { k: h.k, dx: handleOf(h.k).x - p.x }; draw(); return; }
    pick(h.i);
    const now = Date.now();
    if (lastTap.i === h.i && now - lastTap.t < 350) { // double-tap: back to flat
      const bp = id + ".eq." + h.i; if (hasGain(band(h.i).shape)) put(bp + ".gain", 0); lastTap = { i: -1, t: 0 }; draw(); return;
    }
    lastTap = { i: h.i, t: now };
    const o = dotOf(h.i); drag1 = { i: h.i, dx: o.x - p.x, dy: o.y - p.y, moved: false };
  });
  svg.addEventListener("pointermove", e => {
    if (!pts.has(e.pointerId)) return;
    const p = at(e); pts.set(e.pointerId, p);
    if (pinch && pts.size >= 2) {
      const [a, b] = [...pts.values()], dd = Math.max(20, Math.hypot(a.x - b.x, a.y - b.y));
      const q = Math.max(.3, Math.min(10, pinch.q * pinch.d / dd)); put(id + ".eq." + pinch.i + ".q", Math.round(q * 100) / 100); draw(); return;
    }
    if (drag2) {
      const f = fAt(p.x + drag2.dx), lim = drag2.k === "hpf" ? [20, 1000] : [1000, 20000];
      put(id + "." + drag2.k + ".freq", Math.round(Math.max(lim[0], Math.min(lim[1], f)))); draw(); return;
    }
    if (!drag1) return;
    const bp = id + ".eq." + drag1.i, b = band(drag1.i);
    let f = fAt(p.x + drag1.dx); f = Math.round(f * (f < 100 ? 10 : 1)) / (f < 100 ? 10 : 1);
    put(bp + ".freq", Math.max(20, Math.min(20000, f)));
    if (hasGain(b.shape)) put(bp + ".gain", Math.round(Math.max(-15, Math.min(15, dbAt(p.y + drag1.dy))) * 2) / 2);
    draw();
  });
  const up = e => {
    if (!pts.has(e.pointerId)) return; pts.delete(e.pointerId);
    if (pts.size < 2) pinch = null;
    if (!pts.size) { drag1 = null; if (drag2) { drag2 = null; draw(); } }
  };
  svg.addEventListener("pointerup", up); svg.addEventListener("pointercancel", up); svg.addEventListener("lostpointercapture", up);
  svg.addEventListener("wheel", e => {
    if (!P) return; const h = hit(at(e)); const i = h && h.i !== undefined ? h.i : eqSel[id]; if (i < 0) return;
    e.preventDefault(); pick(i); scaleQ(i, e.deltaY < 0 ? 1.12 : 1 / 1.12);
  }, { passive: false });

  // ---- Under the graph: pick a band, and fine-tune the chosen one ----
  const chips = el("div", { class: "bar eqchips" }), panels = [];
  D().eq.bands.forEach((b0, i) => {
    const c = el("button", { class: "chip", on: { click: () => pick(i) } });
    bind(() => { const b = D().eq.bands[i]; c.textContent = (i + 1) + " " + nice(b.shape) + (b.on ? "" : " (off)"); c.className = "chip" + (eqSel[id] === i ? " sel" : "") + (b.on ? "" : " dim"); });
    chips.append(c);
    const bp = id + ".eq." + i;
    const panel = el("div", { class: "band" },
      el("div", { class: "bh" }, el("b", { text: "Band " + (i + 1) }), el("span", { text: nice(b0.shape) }), el("span", { class: "sp", style: "flex:1" }),
        hasGain(b0.shape) ? el("button", { class: "small", text: "Flat", disabled: !P || null, on: { click: () => { put(bp + ".gain", 0); draw(); } } }) : null,
        toggle("on", bp + ".on", () => D().eq.bands[i].on, { label: on => on ? "on" : "off", disabled: !P })),
      ctl("Freq", bp + ".freq", () => band(i).freq, 20, 20000, "Hz", { log: true, disabled: !P }),
      hasGain(b0.shape) ? ctl("Gain", bp + ".gain", () => band(i).gain, -15, 15, "dB", { reset: 0, disabled: !P, step: .5 }) : null,
      ctl("Width (Q)", bp + ".q", () => band(i).q, .3, 10, "", { log: true, disabled: !P }));
    panels.push(panel);
  });
  function showPanel() { panels.forEach((x, i) => x.style.display = i === eqSel[id] ? "" : "none"); refresh(); }
  const hint = el("p", { class: "faint", text: P ? "Drag a dot: left and right for frequency, up and down for boost or cut. Pinch with two fingers (or use the mouse wheel) to make the chosen band wider or narrower. Double-tap a dot to put it back to flat. LC and HC slide the low and high cut." : "You can see the EQ but not change it. The sound PC decides what each person may change." });
  const box = el("div", {}, el("div", { class: "eqwrap" }, svg), chips, hint, ...panels);
  bind(draw);
  if (window.ResizeObserver) new ResizeObserver(() => draw()).observe(svg);
  showPanel();
  return box;
}

// ---- Tablet: routing grid ------------------------------------------------------------------------------
function routing() {
  const groups = (state.buses || []).filter(b => b.kind === "group");
  app.append(el("p", { class: "note", text: "Tap a crossing to change it. Each change asks to confirm first, because it moves sound somewhere else." }));
  app.append(bankBar(() => render(), k => k !== "main"));
  const b = BANKS.find(x => x[0] === bank) || BANKS[0];
  const t = el("table", { class: "grid" });
  const head = el("tr", {}, el("th", { text: "" }), el("th", { text: "Main" }));
  if (state.mono) head.append(el("th", { text: "Mono / sub" }));
  groups.forEach(g => head.append(el("th", { text: g.name })));
  t.append(head);
  state.strips.filter(b[2]).forEach(s => {
    const tr = el("tr", {}, el("td", {}, el("div", { class: "name" }, el("i", { style: s.colour ? "background:" + s.colour : null }), el("span", { text: (s.kind === "channel" ? s.number + " " : "") + s.name }))));
    tr.append(el("td", {}, toggle("", s.id + ".toMain", () => (findStrip(s.id) || s).toMain, { label: on => on ? "●" : "–" })));
    if (state.mono) tr.append(el("td", {}, toggle("", s.id + ".toMono", () => (findStrip(s.id) || s).toMono, { label: on => on ? "●" : "–" })));
    groups.forEach(g => tr.append(el("td", {}, s.canGroup ? toggle("", s.id + ".group." + g.id, () => ((findStrip(s.id) || s).groups || []).includes(g.id), { label: on => on ? "●" : "–" }) : null)));
    t.append(tr);
  });
  app.append(el("div", { class: "card", style: "overflow-x:auto" }, t));
}

// ---- Tablet: scenes, cues, recorder, tablets ------------------------------------------------------------
function scenes() {
  const cues = state.cues || [];
  const cur = cues.findIndex(c => c.current);
  app.append(el("div", { class: "bar", style: "margin-bottom:12px" },
    el("button", { class: "gold", style: "font-size:18px; padding:14px 22px", text: state.next ? "GO  " + state.next : "No next cue", disabled: !state.next, on: { click: () => send({ t: "go" }) } }),
    el("button", { text: "Back one", disabled: cur <= 0, on: { click: () => send({ t: "back" }) } })));
  const cl = el("div", { class: "list" });
  cues.forEach((c, i) => cl.append(el("div", { class: "item" + (c.current ? " cur" : "") }, el("span", { class: "faint", text: String(i + 1) }),
    el("div", { class: "t" }, el("b", { text: c.name }), c.notes ? el("span", { class: "faint", text: c.notes }) : null),
    el("button", { class: "small", text: c.current ? "Live" : "Go here", disabled: c.current, on: { click: () => send({ t: "go", id: c.id }) } }))));
  if (!cues.length) cl.append(el("p", { class: "note", text: "No cues in the show yet (they are made on the PC, Show page)." }));
  const sn = el("div", { class: "list" });
  (state.snapshots || []).forEach(x => sn.append(el("div", { class: "item" }, el("div", { class: "t" }, el("b", { text: x.name }), x.notes ? el("span", { class: "faint", text: x.notes }) : null),
    el("button", { class: "small", text: "Recall", on: { click: () => send({ t: "recall", id: x.id, snapshot: true }) } }))));
  if (!(state.snapshots || []).length) sn.append(el("p", { class: "note", text: "No snapshots yet." }));
  const sc = el("div", { class: "list" });
  (state.scenes || []).forEach(x => sc.append(el("div", { class: "item" }, el("div", { class: "t" }, el("b", { text: x.name }), x.notes ? el("span", { class: "faint", text: x.notes }) : null),
    el("button", { class: "small", text: "Recall", on: { click: () => send({ t: "recall", id: x.id, snapshot: false }) } }))));
  if (!(state.scenes || []).length) sc.append(el("p", { class: "note", text: "No scenes yet." }));
  app.append(el("div", { class: "cards" }, card("Show cues", null, cl), card("Snapshots", null, sn), card("Scenes", null, sc)));
  app.append(el("p", { class: "faint", text: "Every recall and cue asks to confirm first. Saving scenes and snapshots stays on the sound PC." }));
}

function record() {
  const time = el("div", { class: "big" }), what = el("div", { class: "note" }), dot = el("span", { class: "recdot" });
  const btn = el("button", { style: "font-size:18px; padding:14px 24px" });
  btn.onclick = () => send({ t: "record", on: !(tape && tape.state === "recording") });
  const left = el("p", { class: "faint" });
  app.append(el("div", { class: "card", style: "max-width:560px" }, el("div", { class: "bar" }, dot, time), what, el("div", { class: "bar", style: "margin-top:14px" }, btn), left));
  const paint = () => {
    const t = tape || { state: "stopped" }; const rec = t.state === "recording";
    const s = Math.floor(t.pos || 0); time.textContent = String(Math.floor(s / 3600)).padStart(2, "0") + ":" + String(Math.floor(s / 60) % 60).padStart(2, "0") + ":" + String(s % 60).padStart(2, "0");
    what.textContent = rec ? "Recording \"" + (t.name || "") + "\"" : t.playback ? "Virtual soundcheck is playing on the PC" : "Not recording";
    dot.className = "recdot" + (rec ? " live" : ""); btn.textContent = rec ? "Stop recording" : "Record"; btn.className = rec ? "" : "red";
    btn.disabled = !rec && (t.playback || !t.ready);
    left.textContent = t.left ? "About " + (t.left >= 120 ? Math.round(t.left / 60) + " hours" : Math.round(t.left) + " minutes") + " of room on the disk with what is armed. Arming channels and naming recordings stays on the PC." : "";
  };
  binds.push(paint); paint();
}

function devices() {
  const list = el("div", { class: "list" });
  (state.devices || []).forEach(x => list.append(el("div", { class: "item" }, el("div", { class: "t" }, el("b", { text: x.name + (x.me ? " (this one)" : "") }), el("span", { class: "faint", text: x.user ? x.user + " · " + x.role : x.role })),
    x.me || !x.device ? null : el("button", { class: "small", text: "Sign out", on: { click: () => send({ t: "signout", device: x.device }) } }),
    x.me || !x.device ? null : el("button", { class: "small off", text: "Block", on: { click: () => send({ t: "signout", device: x.device, block: true }) } }))));
  app.append(card("On the remote now", null, list), el("p", { class: "faint", text: "Signing out means the tablet needs a PIN again. Blocking keeps it off until it is unblocked on the sound PC (Remote tab). People, PINs and permissions are set on the sound PC." }));
}

function meters(m) {
  if (m.tape) tape = m.tape;
  if (!state) return;
  const v = m.v, index = {}; state.strips.forEach((s, i) => index[s.id] = i);
  document.querySelectorAll("[data-id]").forEach(r => {
    const id = r.dataset.id; let p = id === state.mix && state.role === "musician" ? v[v.length - 1] : v[index[id]];
    p = p || 0; const db = p > 0 ? 20 * Math.log10(p) : -100; const w = Math.max(0, Math.min(100, (db + 60) / 60 * 100));
    const b = r.querySelector(".hmeter b, .vmeter b"); if (!b) return;
    if (b.parentElement.classList.contains("vmeter")) b.style.height = w + "%"; else b.style.width = w + "%";
    b.style.background = db > -3 ? "var(--red)" : db > -12 ? "var(--amber)" : "var(--green)";
  });
  if (view === "record") refresh();
}

connect();
</script>
</body>
</html>
""";
}
