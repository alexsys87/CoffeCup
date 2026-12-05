namespace CoffeCup.Core.Web;

/// <summary>The single page of the web interface: no external resources, English and Russian texts.</summary>
internal static class WebPage
{
    public const string Html = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>CoffeCup</title>
<style>
:root { color-scheme: light dark; --bg:#f3f3f3; --card:#fff; --fg:#1b1b1b; --muted:#666; --accent:#b4622a; --ok:#0f7b0f; --line:#e0e0e0; }
@media (prefers-color-scheme: dark) { :root { --bg:#202020; --card:#2b2b2b; --fg:#f0f0f0; --muted:#aaa; --accent:#e08a4a; --ok:#6ccb5f; --line:#3a3a3a; } }
* { box-sizing: border-box; }
body { margin:0; font-family: "Segoe UI", system-ui, sans-serif; background:var(--bg); color:var(--fg); }
main { max-width: 560px; margin: 0 auto; padding: 16px; }
.card { background:var(--card); border:1px solid var(--line); border-radius:10px; padding:16px; margin-bottom:12px; }
.head { display:flex; align-items:center; gap:16px; }
.head svg { width:72px; height:72px; flex:none; }
h1 { font-size:22px; margin:0 0 4px; }
.muted { color:var(--muted); font-size:14px; }
.on { color: var(--ok); }
.row { display:flex; flex-wrap:wrap; gap:8px; margin-top:8px; }
button { font:inherit; padding:10px 14px; border-radius:6px; border:1px solid var(--line); background:var(--bg); color:var(--fg); cursor:pointer; }
button.primary { background:var(--accent); border-color:var(--accent); color:#fff; }
button:disabled { opacity:.5; }
.metrics { display:grid; grid-template-columns: repeat(3, 1fr); gap:8px; text-align:center; }
.metrics b { display:block; font-size:20px; }
input { font:inherit; padding:9px; border-radius:6px; border:1px solid var(--line); background:var(--bg); color:var(--fg); width:110px; }
#err { color:#c42b1c; }
</style>
</head>
<body>
<main>
  <div class="card head">
    <svg id="cup" viewBox="0 0 64 64" aria-hidden="true">
      <g id="steam" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" opacity=".55">
        <path d="M22 6c-3 4 3 7 0 12"/><path d="M31 4c-3 4 3 7 0 12"/><path d="M40 6c-3 4 3 7 0 12"/>
      </g>
      <path d="M50 30h3a7 7 0 0 1 0 14h-4" fill="none" stroke="#8a4a1f" stroke-width="4"/>
      <path d="M10 24h42l-4 26a6 6 0 0 1-6 5H20a6 6 0 0 1-6-5z" fill="#c8742c"/>
      <ellipse id="coffee" cx="31" cy="25" rx="20" ry="3.5" fill="#4b2a17"/>
      <ellipse cx="31" cy="58" rx="26" ry="4" fill="#8a4a1f" opacity=".6"/>
    </svg>
    <div>
      <h1 id="state">…</h1>
      <div class="muted" id="reasons"></div>
      <div class="muted" id="timer"></div>
    </div>
  </div>

  <div class="card">
    <div class="row">
      <button class="primary" id="toggle"></button>
      <button data-t="60">1 h</button><button data-t="120">2 h</button><button data-t="180">3 h</button><button data-t="240">4 h</button>
    </div>
    <div class="row">
      <button id="extend"></button>
      <input id="until" placeholder="07:00" inputmode="numeric"><button id="untilBtn"></button>
    </div>
    <div class="row"><button id="monitor"></button></div>
  </div>

  <div class="card metrics">
    <div><b id="cpu">–</b><span class="muted">CPU</span></div>
    <div><b id="gpu">–</b><span class="muted">GPU</span></div>
    <div><b id="net">–</b><span class="muted" id="netLabel"></span></div>
  </div>

  <div class="card" id="pinCard" hidden>
    <div class="muted" id="pinText"></div>
    <div class="row"><input id="pin" type="password" inputmode="numeric"><button class="primary" id="pinBtn">OK</button></div>
  </div>
  <div class="muted" id="foot"></div>
  <div id="err"></div>
</main>
<script>
const T = {
  en: { awake: "The computer will not sleep", sleepy: "The computer may sleep", turnOn: "Keep awake", turnOff: "Turn off",
        extend: "+30 min", until: "Until", monitor: "Turn off the monitor", left: "Timer: {0} left (until {1})",
        pin: "Enter the PIN set in CoffeCup", net: "KB/s", none: "Sleep is allowed",
        blocked: { onBattery: "Paused: on battery", lowBattery: "Paused: low battery" },
        r: { manual: "turned on", timer: "timer", schedule: "schedule", cpu: "CPU load", gpu: "GPU load", network: "network traffic", process: "process {0}", audio: "sound playing" } },
  ru: { awake: "Компьютер не уснёт", sleepy: "Компьютер может уснуть", turnOn: "Не давать спать", turnOff: "Выключить",
        extend: "+30 мин", until: "До", monitor: "Выключить монитор", left: "Таймер: осталось {0} (до {1})",
        pin: "Введите PIN, заданный в CoffeCup", net: "КБ/с", none: "Сон разрешён",
        blocked: { onBattery: "Пауза: работа от батареи", lowBattery: "Пауза: низкий заряд батареи" },
        r: { manual: "включено вручную", timer: "таймер", schedule: "расписание", cpu: "загрузка ЦП", gpu: "загрузка видеокарты", network: "сетевой трафик", process: "процесс {0}", audio: "играет звук" } }
};
let lang = (navigator.language || "en").startsWith("ru") ? "ru" : "en";
let status = null;
const $ = id => document.getElementById(id);
const fmt = (s, ...a) => s.replace(/\{(\d)\}/g, (_, i) => a[i]);
const pin = () => localStorage.getItem("coffecup-pin") || "";

async function api(path, method) {
  const r = await fetch(path, { method: method || "GET", headers: { "X-Pin": pin() } });
  if (r.status === 401) { $("pinCard").hidden = false; throw new Error("PIN"); }
  if (!r.ok) throw new Error(r.status + " " + r.statusText);
  $("pinCard").hidden = true;
  return r.json();
}

function dur(sec) {
  sec = Math.max(0, Math.round(sec)); const h = Math.floor(sec / 3600), m = Math.floor(sec % 3600 / 60), s = sec % 60;
  return h ? `${h}:${String(m).padStart(2, "0")}:${String(s).padStart(2, "0")}` : `${m}:${String(s).padStart(2, "0")}`;
}

function render() {
  if (!status) return;
  lang = status.language === "ru" ? "ru" : "en";
  const t = T[lang];
  document.documentElement.lang = lang;
  $("state").textContent = status.awake ? t.awake : t.sleepy;
  $("state").className = status.awake ? "on" : "";
  $("steam").style.display = status.awake ? "" : "none";
  $("coffee").style.fill = status.awake ? "#4b2a17" : "#8f8f8f";
  const reasons = status.reasons.map(r => fmt(t.r[r] || r, status.process || ""));
  let line = reasons.length ? reasons.join(", ") : t.none;
  if (status.powerBlock !== "none") line = (t.blocked[status.powerBlock] || status.powerBlock) + (reasons.length ? " · " + line : "");
  $("reasons").textContent = line;
  $("timer").textContent = status.timerRemainingSeconds != null
    ? fmt(t.left, dur(status.timerRemainingSeconds), new Date(status.timerUntil).toLocaleTimeString(lang, { hour: "2-digit", minute: "2-digit" })) : "";
  const manual = status.mode !== "off";
  $("toggle").textContent = manual ? t.turnOff : t.turnOn;
  $("extend").textContent = t.extend;
  $("untilBtn").textContent = t.until;
  $("monitor").textContent = t.monitor;
  $("pinText").textContent = t.pin;
  $("netLabel").textContent = t.net;
  $("cpu").textContent = status.cpuPercent != null ? Math.round(status.cpuPercent) + "%" : "–";
  $("gpu").textContent = status.gpuPercent != null ? Math.round(status.gpuPercent) + "%" : "–";
  $("net").textContent = status.networkKBps != null ? Math.round(status.networkKBps) : "–";
  $("foot").textContent = `${status.machine} · CoffeCup ${status.version}`;
}

async function refresh() {
  try { status = await api("/api/status"); $("err").textContent = ""; render(); }
  catch (e) { if (e.message !== "PIN") $("err").textContent = e.message; }
}
async function post(path) {
  try { status = await api(path, "POST"); $("err").textContent = ""; render(); }
  catch (e) { if (e.message !== "PIN") $("err").textContent = e.message; }
}

$("toggle").onclick = () => post(status && status.mode !== "off" ? "/api/off" : "/api/on");
document.querySelectorAll("[data-t]").forEach(b => b.onclick = () => post("/api/timer?minutes=" + b.dataset.t));
$("extend").onclick = () => post("/api/extend?minutes=30");
$("untilBtn").onclick = () => post("/api/until?time=" + encodeURIComponent($("until").value));
$("monitor").onclick = () => post("/api/monitor-off");
$("pinBtn").onclick = () => { localStorage.setItem("coffecup-pin", $("pin").value); refresh(); };
refresh();
setInterval(refresh, 3000);
</script>
</body>
</html>
""";
}
