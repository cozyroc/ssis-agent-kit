// Shared by the benchmark pages: data loading, formatting and a sortable table.
const NAMES = {
  luna6: "Luna 6", terra61: "Terra 6.1", sol62: "Sol 6.2", astra62: "Astra 6.2", astra63: "Astra 6.3",
  sonnet55: "Sonnet 5.5", opus55: "Opus 5.5",
  "qwen4-max": "Qwen4 Max", "kimi-k3.1-pro": "Kimi K3.1 Pro", "gemini-4-argon": "Gemini 4 Argon",
  "glm-5.4": "GLM 5.4", "grok-4.7": "Grok 4.7",
  "deepseek-v4.1-flash": "DeepSeek V4.1 Flash 1017", "deepseek-v4.1-flash-1214": "DeepSeek V4.1 Flash 1214",
  "gemini-4-neon": "Gemini 4 Neon", "gemini-4-hydrogen": "Gemini 4 Hydrogen", "gemini-helium": "Gemini Helium"
};
const TASKS = ["CustomerSales", "Ingest", "Delta"];
const name = m => NAMES[m] || m;

function parseCsv(text) {
  const lines = text.trim().split(/\r?\n/);
  const head = lines.shift().split(",");
  return lines.map(l => { const v = l.split(","), o = {}; head.forEach((h, i) => o[h] = v[i]); return o; });
}
const median = a => { const s = [...a].sort((x, y) => x - y), n = s.length; return n % 2 ? s[(n - 1) / 2] : (s[n / 2 - 1] + s[n / 2]) / 2; };
const usd = v => v == null ? "" : "$" + (v < 0.1 ? v.toFixed(3) : v.toFixed(2));
const secs = v => v == null ? "" : Math.round(v).toLocaleString("en-US") + " s";
const mtok = v => v == null ? "" : (v / 1e6).toFixed(2) + "M";
const pct = v => v == null ? "" : Math.round(v * 100) + "%";

// A small sortable table: cols = [{key, label, num, fmt, html, group}]
function sortable(el, cols, rows, sortKey, asc, groups) {
  let key = sortKey, up = asc;
  function draw() {
    const col = cols.find(c => c.key === key);
    const val = r => col.sortVal ? col.sortVal(r) : r[key];
    const sorted = [...rows].sort((a, b) => {
      const x = val(a), y = val(b);
      if (x == null && y == null) return 0;
      if (x == null) return 1; if (y == null) return -1;   // blanks always last
      const d = typeof x === "number" ? x - y : String(x).localeCompare(String(y));
      return up ? d : -d;
    });
    let h = "<thead>";
    if (groups) h += "<tr>" + groups.map(g => `<th class="group" colspan="${g[1]}">${g[0]}</th>`).join("") + "</tr>";
    h += "<tr>" + cols.map(c => `<th data-k="${c.key}" class="${c.num ? "num" : ""} ${c.key === key ? "sorted" : ""}">${c.label}<span class="arr">${c.key === key ? (up ? "▲" : "▼") : "↕"}</span></th>`).join("") + "</tr></thead><tbody>";
    for (const r of sorted)
      h += "<tr>" + cols.map(c => `<td class="${c.num ? "num" : ""} ${c.key === key ? "sortcol" : ""}">${c.html ? c.html(r) : (c.fmt ? c.fmt(r[c.key]) : (r[c.key] ?? ""))}</td>`).join("") + "</tr>";
    el.innerHTML = h + "</tbody>";
    el.querySelectorAll("th[data-k]").forEach(th => th.onclick = () => {
      const k = th.dataset.k;
      if (k === key) up = !up; else { key = k; up = true; }
      draw();
    });
  }
  draw();
  return { set(newRows) { rows = newRows; draw(); } };
}

// OpenCode files: [file, arm]. Their rows count only when counted=True.
const OPENCODE = [["opencode-r26-r30.csv", "kit"], ["opencode-nokit-r41-r43.csv", "nokit"]];

// Held-out tasks. Set 1 was later used to improve the kit; set 2 was written after that and never used to change it.
// The third entry renames tasks: Change ran again after the kit gained in-place editing (no longer held out then).
const HELDOUT_SETS = [["heldout-r47-r52.csv", 1, ["Dimension", "Reconcile", "Change"]], ["heldout-r59-r76.csv", 2, ["Regions", "WideReport", "Restart"]],
                      ["heldout-r81-r98.csv", 2, ["Regions", "WideReport", "Restart"]],
                      ["heldout-r117-r122.csv", 2, ["Regions", "WideReport", "Restart"]],
                      ["heldout-r129-r131.csv", 2, ["Regions", "WideReport", "Restart"]],
                      ["heldout-r132-r134.csv", 2, ["Regions", "WideReport", "Restart"]],
                      ["heldout-r123-r128.csv", 2, ["Regions", "WideReport", "Restart"], null, true],
                      ["heldout-r135-r137.csv", 2, ["Regions", "WideReport", "Restart"], null, true],
                      ["heldout-r138-r143.csv", 2, ["Regions", "WideReport", "Restart"], null, true],
                      ["heldout-r146-r163.csv", 2, ["Regions", "WideReport", "Restart"], null, true],
                      ["heldout-change-r77-r78.csv", 1, ["Change"], { Change: "Change, after the fix" }]];
const HELDOUT_TASKS = [...new Set(HELDOUT_SETS.flatMap(h => h[2].map(t => (h[3] || {})[t] || t)))];
// Astra 6.3 on all nine tasks, two runs per task and arm (rounds 99-116): its development-task rows join load(),
// its set 1 and set 2 rows join loadHeldout().
const ALL_NINE = ["astra63-r99-r107.csv", "astra63-r108-r116.csv"];
const SET_OF = { Dimension: 1, Reconcile: 1, Change: 1, Regions: 2, WideReport: 2, Restart: 2 };
const runRow = r => ({ arm: r.arm, task: r.task, round: r.round, model: r.model, oc: false, passed: r.passed === "True",
  seconds: +r.seconds, tokens: +r.input_tokens, cached: +r.cached_input_tokens, out: +r.output_tokens, steps: +r.steps, cost: +r.cost_usd });
const loadAllNine = () => Promise.all(ALL_NINE.map(f => fetch("data/" + f).then(r => r.text()))).then(ts => ts.flatMap(t => parseCsv(t).map(runRow)));
async function loadHeldout() {
  const [texts, nine] = await Promise.all([Promise.all(HELDOUT_SETS.map(h => fetch("data/" + h[0]).then(r => r.text()))), loadAllNine()]);
  return [...nine.filter(r => SET_OF[r.task]).map(r => ({ ...r, set: SET_OF[r.task] })), ...texts.flatMap((text, i) => parseCsv(text).map(r => ({
    set: HELDOUT_SETS[i][1], arm: r.arm, task: (HELDOUT_SETS[i][3] || {})[r.task] || r.task, round: r.round, model: r.model.replace(/low$/, ""), oc: !!HELDOUT_SETS[i][4], passed: r.passed === "True",
    seconds: +r.seconds, tokens: +r.input_tokens, cached: +r.cached_input_tokens, out: +r.output_tokens,
    steps: +r.steps, cost: +r.cost_usd
  })))];
}

// Gemini through Antigravity, three repeats: Neon and Hydrogen on all nine tasks, Helium on held-out set 2. Tokens from the
// Antigravity transcripts, cost at Google list prices.
const GEMINI_FILES = ["gemini-g121001-g121139.csv", "gemini-helium-h121901-h121923.csv"];
const ALL_TASKS = [["CustomerSales", "Dev"], ["Ingest", "Dev"], ["Delta", "Dev"], ["Dimension", "Set 1"], ["Reconcile", "Set 1"],
                   ["Change", "Set 1"], ["Regions", "Set 2"], ["WideReport", "Set 2"], ["Restart", "Set 2"]];
async function loadGemini() {
  const texts = await Promise.all(GEMINI_FILES.map(f => fetch("data/" + f).then(r => r.text())));
  return texts.flatMap(t => parseCsv(t)).map(r => ({ arm: r.arm, task: r.task, round: r.round, repeat: +r.repeat, model: r.model, passed: r.passed === "True",
    seconds: +r.seconds, tokens: +r.input_tokens, cached: +r.cached_input_tokens, out: +r.output_tokens, steps: +r.steps,
    cost: +r.cost_usd, accept: r.acceptance_runs === "" ? null : +r.acceptance_runs }));
}

async function load() {
  const get = f => fetch("data/" + f).then(r => r.text());
  const [[a, ...ocs], nine] = await Promise.all([Promise.all(["costs-r20-r40.csv", ...OPENCODE.map(o => o[0])].map(get)), loadAllNine()]);
  const runs = parseCsv(a).map(r => ({
    arm: r.arm, task: r.task, round: r.round, model: r.model, oc: false, passed: r.passed === "True",
    seconds: +r.seconds, tokens: +r.input_tokens, cached: +r.cached_input_tokens, out: +r.output_tokens,
    steps: +r.steps, cost: +r.cost_usd
  }));
  ocs.forEach((text, i) => { for (const r of parseCsv(text)) if (r.counted === "True") runs.push({
    arm: OPENCODE[i][1], task: r.task, round: r.round, model: r.model, oc: true, passed: r.passed === "True",
    seconds: +r.seconds, tokens: +r.input_tokens, cached: null, out: +r.output_tokens,
    steps: +r.steps, cost: +r.cost_usd
  }); });
  runs.push(...nine.filter(r => TASKS.includes(r.task)));
  return runs;
}

function cell(runs) {   // median of a model/arm/task group
  if (!runs.length) return null;
  return { n: runs.length, pass: runs.every(r => r.passed),
    seconds: median(runs.map(r => r.seconds)), tokens: median(runs.map(r => r.tokens)),
    cost: median(runs.map(r => r.cost)), steps: median(runs.map(r => r.steps)) };
}

// Model name with a ¹ when it ran through OpenCode.
function labeller(runs) {
  const oc = new Set(runs.filter(r => r.oc).map(r => r.model));
  return m => name(m) + (oc.has(m) ? "<sup>¹</sup>" : "");
}
