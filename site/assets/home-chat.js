/* Homepage inline AI console — index.html only.
 * Google-style centered chatbox. Reuses the support-bot KB + Worker logic
 * (tokenize / scoreEntry / search / md), but renders inline into the page
 * instead of a floating panel. Self-contained, no dependency on support-bot.js.
 *
 * Search local support notes first. The external AI receives only the approved
 * excerpt and public project context after a one-time review. Issue drafts
 * stay in the browser until the visitor copies them elsewhere.
 *
 * CORS note: the Worker only allows Origin https://kuschel-code.github.io and
 * localhost:8080, so live AI answers work on the deployed site / localhost:8080.
 * From file:// the Worker returns 403 -> the chat falls back to the GitHub path.
 */
(function () {
  "use strict";
  if (window.__homeChatLoaded) return;
  window.__homeChatLoaded = true;

  var form = document.getElementById("hc-form");
  if (!form) return; // not the homepage

  var REPO = "Kuschel-code/JellyfinUpscalerPlugin";
  var WORKER = "https://upscaler-support-chat.weltraumaffe02.workers.dev";
  var KB = null;

  // Maps KB entry id -> deep-link doc page (mirrors support-bot.js DOC_MAP).
  var DOC_MAP = {
    "native-setup": "advisor.html", "docker-images": "deployment.html", "gpu-device-not-available": "hardware.html",
    "hdr-support": "features.html", "service-busy": "troubleshooting.html", "object-masking": "features.html",
    "face-restore": "features.html", "video-filters": "features.html",
    "install-checksum": "installation.html", "no-newer-version": "installation.html",
    "not-supported-abi": "installation.html", "docker-unreachable": "troubleshooting.html",
    "gpu-on-cpu": "hardware.html", "intel-arc-wsl2": "hardware.html",
    "onnx-reshape-fp16": "troubleshooting.html", "api-token": "configuration.html",
    "non-admin-users": "security.html", "aspect-ratio-43": "troubleshooting.html",
    "amd-vulkan": "hardware.html", "nvidia-error": "hardware.html",
    "realtime-webgl": "features.html", "job-stuck-95": "troubleshooting.html",
    "choose-model": "models.html", "nas-setup": "deployment.html",
    "select-library": "configuration.html", "old-docker-tag": "deployment.html",
    "getting-started": "installation.html"
  };

  var STOP = { the: 1, a: 1, an: 1, is: 1, are: 1, my: 1, i: 1, to: 1, of: 1, on: 1, in: 1, it: 1, and: 1, or: 1, for: 1, with: 1, how: 1, do: 1, does: 1, can: 1, why: 1, when: 1, me: 1, you: 1, not: 1, no: 1, get: 1, getting: 1, should: 1, which: 1, use: 1 };

  // --- helpers (lifted from support-bot.js) ---
  function esc(s) { return String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;"); }

  function md(text) {
    var parts = String(text).split(/```/), out = "";
    for (var i = 0; i < parts.length; i++) {
      if (i % 2 === 1) { out += "<pre><code>" + esc(parts[i].replace(/^\n/, "")) + "</code></pre>"; continue; }
      var x = esc(parts[i]);
      x = x.replace(/`([^`]+)`/g, "<code>$1</code>");
      x = x.replace(/\*\*([^*]+)\*\*/g, "<strong>$1</strong>");
      x = x.replace(/\[([^\]\n]+)\]\((https?:\/\/[^\s)]+)\)|(https?:\/\/[^\s)<]*[^\s)<.,;:!?])/g, function (_, label, url, bare) {
        return '<a href="' + (url || bare) + '" target="_blank" rel="noopener">' + (label || bare) + "</a>";
      });
      x = x.replace(/^#{1,4} +(.+)$/gm, "<strong>$1</strong>").replace(/^[*-] +/gm, "• ");
      x = x.replace(/\n/g, "<br>");
      out += x;
    }
    return out;
  }

  // --- query understanding (the same block lives in home-chat.js and support-bot.js) ---
  // The knowledge base is written in English. The old ASCII-only split cut German
  // words with an umlaut in two ("prüfsumme" -> "pr" + "fsumme") and a typo matched
  // nothing, so both fell through to the AI - or to "offline" when the Worker was
  // down. Words now keep their accents, a German word also counts as its English KB
  // term, and a query word of 5+ letters matches a keyword one typo away.
  var STOP_DE = { der: 1, die: 1, das: 1, und: 1, oder: 1, ist: 1, sind: 1, ich: 1, mein: 1, meine: 1, meinen: 1, mir: 1, mich: 1, wie: 1, was: 1,
    warum: 1, wieso: 1, weshalb: 1, wann: 1, nicht: 1, kein: 1, keine: 1, keinen: 1, mit: 1, auf: 1, "für": 1, fuer: 1, bei: 1, von: 1, vom: 1,
    zu: 1, zum: 1, zur: 1, im: 1, ein: 1, eine: 1, einen: 1, einem: 1, es: 1, er: 1, sie: 1, wir: 1, ihr: 1, kann: 1, "können": 1, koennen: 1,
    habe: 1, hat: 1, haben: 1, wird: 1, werden: 1, wurde: 1, dem: 1, den: 1, des: 1, bitte: 1, hallo: 1, danke: 1, auch: 1, noch: 1, schon: 1,
    nur: 1, dann: 1, aber: 1, wenn: 1, als: 1, aus: 1, so: 1, man: 1, mal: 1, ja: 1, da: 1, hier: 1, "über": 1, ueber: 1, um: 1, soll: 1,
    sollte: 1, muss: 1, gibt: 1, geht: 1 };
  var DE = {
    installieren: "install", installiert: "install", installation: "install", installiere: "install",
    "prüfsumme": "checksum", pruefsumme: "checksum", "prüfsummenfehler": "checksum mismatch",
    aktualisieren: "update", aktualisierung: "update", aktualisiert: "update", neueste: "latest version", neuste: "latest version", neuere: "newer",
    "unterstützt": "supported", unterstuetzt: "supported", inkompatibel: "incompatible", kompatibel: "compatible",
    verbindung: "connect connection", verbinden: "connect", erreichbar: "reachable", unerreichbar: "unreachable",
    grafikkarte: "gpu", grafikkarten: "gpu", graka: "gpu", prozessor: "cpu",
    langsam: "slow", ruckelt: "slow stutter", ruckeln: "slow stutter", stockt: "slow stutter", ruckler: "stutter",
    fehler: "error", fehlermeldung: "error", absturz: "crash", "stürzt": "crash", "abgestürzt": "crash", kaputt: "broken",
    knopf: "button", "schaltfläche": "button", schaltflaeche: "button", taste: "button",
    fehlt: "missing", fehlen: "missing", fehlend: "missing", verschwunden: "missing disappears",
    modell: "model", modelle: "model", welches: "which", welche: "which", welcher: "which", empfehlung: "recommend", empfohlen: "recommended",
    speichern: "save", gespeichert: "save saved", einstellungen: "settings", einstellung: "settings", konfiguration: "configuration",
    bibliothek: "library", bibliotheken: "library libraries", mediathek: "library",
    "hängt": "stuck", haengt: "stuck", "hängen": "stuck", steckt: "stuck",
    gestreckt: "stretched", verzerrt: "stretched", "seitenverhältnis": "aspect ratio", seitenverhaeltnis: "aspect ratio",
    gesicht: "face", gesichter: "face faces", tiere: "animals", tier: "animals", hund: "dog animals", hunde: "dog animals", katze: "cat animals", katzen: "cat animals",
    abdecken: "cover mask", verdecken: "cover mask", verpixeln: "blur mask", ausblenden: "mask",
    anfragen: "requests", anfrage: "request", ausgelastet: "busy", "beschäftigt": "busy",
    benutzer: "users", nutzer: "users", berechtigung: "permission", rechte: "permission admin",
    passwort: "token", "schlüssel": "token key", herunterladen: "download", runterladen: "download", dateien: "files", datei: "file",
    wo: "where", "auflösung": "resolution", aufloesung: "resolution", echtzeit: "realtime real-time", wiedergabe: "playback", abspielen: "playback",
    stapelverarbeitung: "batch", auftrag: "job", "aufträge": "jobs", warteschlange: "queue", ordner: "folder",
    zeichentrick: "anime cartoon", trickfilm: "anime cartoon", bild: "image frame", bilder: "images frames", helligkeit: "brightness", farben: "color",
    laden: "load", "lädt": "load", funktioniert: "works", startet: "start", einrichten: "setup", einrichtung: "setup", anleitung: "guide"
  };
  function tokenize(s) {
    var out = [];
    String(s).toLowerCase().split(/[^a-z0-9.#+À-ɏ]+/).forEach(function (w) {
      if (w.length < 2 || STOP[w] || STOP_DE[w]) return;
      if (out.indexOf(w) === -1) out.push(w);
      var en = DE[w] || DE[w.replace(/(en|er|es|e|n|s)$/, "")];
      if (en) en.split(" ").forEach(function (t) { if (out.indexOf(t) === -1) out.push(t); });
    });
    return out;
  }
  // true when a and b differ by one insertion, deletion, substitution or adjacent swap
  function near(a, b) {
    if (a === b) return true;
    var la = a.length, lb = b.length, i = 0;
    if (Math.abs(la - lb) > 1) return false;
    while (i < la && i < lb && a.charAt(i) === b.charAt(i)) i++;
    if (la === lb) {
      if (a.slice(i + 1) === b.slice(i + 1)) return true;
      return a.charAt(i) === b.charAt(i + 1) && a.charAt(i + 1) === b.charAt(i) && a.slice(i + 2) === b.slice(i + 2);
    }
    return la > lb ? a.slice(i + 1) === b.slice(i) : a.slice(i) === b.slice(i + 1);
  }
  function scoreEntry(e, tokens, raw) {
    var hay = (e.keywords || []).join(" ").toLowerCase(), title = (e.title || "").toLowerCase(), s = 0, words = null;
    for (var i = 0; i < tokens.length; i++) {
      var tk = tokens[i], hit = 0;
      if (hay.indexOf(tk) !== -1) hit += 3;
      if (title.indexOf(tk) !== -1) hit += 2;
      if (!hit && tk.length > 4 && tk.charAt(tk.length - 1) === "s") {   // plural of a keyword
        var one = tk.slice(0, -1);
        if (hay.indexOf(one) !== -1) hit += 3;
        if (title.indexOf(one) !== -1) hit += 2;
      }
      if (!hit && tk.length >= 5) {                                       // one typo away
        words = words || (hay + " " + title).split(/[^a-z0-9.#+À-ɏ]+/);
        for (var w = 0; w < words.length; w++) { if (words[w].length >= 4 && near(tk, words[w])) { hit = 2; break; } }
      }
      s += hit;
    }
    (e.keywords || []).forEach(function (k) { if (k.indexOf(" ") !== -1 && raw.indexOf(k) !== -1) s += 5; });
    return s;
  }
  function search(query) {
    var raw = query.toLowerCase(), tokens = tokenize(query);
    if (!KB || !tokens.length) return [];
    return KB.entries.map(function (e) { return { e: e, s: scoreEntry(e, tokens, raw) }; })
      .filter(function (r) { return r.s > 0; }).sort(function (a, b) { return b.s - a.s; });
  }

  // Keep the stable channel as the baseline for support diagnostics.
  var LATEST = null, ALPHA = null;
  var releasesReady = window.upscalerReleases.then(function (data) {
    LATEST = data.stable;
    ALPHA = data.alpha;
  });

  // --- importable-models catalog (OpenModelDB) ---------------------------
  // site/models-import.json is the same data the "Importable models" page
  // renders. Loading it here lets the assistant answer questions about any of
  // the ~660 community models (license, size, download) instead of guessing.
  var IMPORT = null; // { generated, direct: [...], convCount }
  function loadImport() {
    fetch("models-import.json", { cache: "no-cache" })
      .then(function (r) { return r.json(); })
      .then(function (d) {
        if (d && d.direct_onnx) {
          IMPORT = {
            generated: d.generated || "",
            direct: d.direct_onnx,
            convCount: (d.requires_conversion || []).length
          };
        }
      })
      .catch(function () { IMPORT = null; });
  }
  loadImport();

  var IMPORT_STOPWORDS = { models: 1, upscale: 1, upscaler: 1, license: 1, download: 1, openmodeldb: 1, convert: 1, "import": 1, imports: 1 };
  function normId(s) { return String(s).toLowerCase().replace(/[^a-z0-9]+/g, ""); }
  // Match catalog entries whose id/name contains a specific-enough query token
  // (>=6 chars, not a generic word). Longest token wins; up to `limit` hits.
  function searchImport(query, limit) {
    if (!IMPORT) return [];
    var tokens = String(query).toLowerCase().split(/[^a-z0-9]+/).filter(function (t) {
      return t.length >= 6 && !IMPORT_STOPWORDS[t];
    });
    if (!tokens.length) return [];
    var hits = [];
    for (var i = 0; i < IMPORT.direct.length; i++) {
      var m = IMPORT.direct[i];
      var hay = normId(m.id) + " " + normId(m.name);
      var best = 0;
      for (var t = 0; t < tokens.length; t++) {
        if (hay.indexOf(tokens[t]) !== -1 && tokens[t].length > best) best = tokens[t].length;
      }
      if (best > 0) hits.push({ m: m, s: best });
    }
    hits.sort(function (a, b) { return b.s - a.s; });
    return hits.slice(0, limit || 3);
  }
  function importHuman(bytes) {
    if (!bytes) return "?";
    var mb = bytes / (1024 * 1024);
    return mb >= 1 ? mb.toFixed(1) + " MB" : (bytes / 1024).toFixed(0) + " KB";
  }
  // compact catalog excerpt for the Worker prompt (kept small; context is capped)
  function importContext(query) {
    if (!IMPORT) return "";
    var out = "IMPORTABLE COMMUNITY MODELS (OpenModelDB, page models-import.html, refreshed weekly): " +
      IMPORT.direct.length + " ready-to-use ONNX + " + IMPORT.convCount +
      " convertible. Import: plugin config page card 'Import Community Model' (v1.8.3.6+) downloads, sha256-verifies and registers the model automatically; manual alternative: POST /models/upload on the AI service or docs/MODEL-HOSTING.md. Since v1.8.3.8 the optional docker7-converter image also converts .pth models to ONNX automatically. NC license = non-commercial.\n";
    var hits = searchImport(query, 3);
    for (var i = 0; i < hits.length; i++) {
      var m = hits[i].m;
      out += "- " + m.name + " (" + m.scale + "x, " + m.architecture + ", " +
        (m.license || "license unclear") + ", " + importHuman(m.size_bytes) + ") " + m.omdb_url + "\n";
    }
    return out.slice(0, 900) + "\n";
  }
  function renderImportHit(m) {
    var nc = /NC/i.test(m.license || "");
    var lic = m.license ? esc(m.license) + (nc ? " — <strong>non-commercial</strong>" : "") : "license unclear — verify with the author";
    var txt = "<strong>" + esc(m.name) + "</strong> — importable community model (OpenModelDB)<br>" +
      esc(String(m.scale)) + "× · <code>" + esc(m.architecture) + "</code> · " + importHuman(m.size_bytes) +
      " · License: " + lic + "<br>" +
      "Import today: download the ONNX, verify sha256" +
      (m.sha256 ? " (<code>" + esc(m.sha256.slice(0, 12)) + "…</code>)" : "") +
      " — easiest: import it directly on the plugin config page (card <em>Import Community Model</em>, v1.8.3.6+). Manual alternative: upload it via <code>POST /models/upload</code> on your AI service — either way it appears in the plugin's model list immediately.";
    return srcLabel("kb", "Importable model") + txt +
      '<div class="hc-rel">' +
      (/^https?:\/\//i.test(m.download_url || "") ? '<a href="' + esc(m.download_url) + '" target="_blank" rel="noopener">Download ONNX</a> &nbsp;·&nbsp; ' : "") +
      '<a href="' + esc(m.omdb_url) + '" target="_blank" rel="noopener">OpenModelDB</a> &nbsp;·&nbsp; ' +
      '<a href="models-import.html">All importable models</a></div>';
  }

  // authoritative live facts, prepended to every Worker prompt
  function currentFacts() {
    return tools.facts(LATEST, ALPHA);
  }

  // Keep previous messages out of requests, including follow-up prompts.
  function workerContext(query) {
    var out = currentFacts() + importContext(query);
    if (!KB || !KB.entries) return out.slice(0, 5900);
    var ranked = KB.entries.map(function (e) { return { e: e, s: scoreEntry(e, tokenize(query), query.toLowerCase()) }; })
      .sort(function (a, b) { return b.s - a.s; });
    // The excerpt is capped. Matching answers help the AI more than a list of every title.
    if (!ranked[0].s) out += "Support topics: " + KB.entries.map(function (e) { return e.title; }).join("; ") + "\n\n";
    else ranked = ranked.filter(function (r) { return r.s > 0; });
    for (var i = 0; i < ranked.length && out.length < 5300; i++) {
      out += "## " + ranked[i].e.title + "\n" + ranked[i].e.answer + "\n\n";
    }
    return out.slice(0, 5900);
  }

  // --- log analysis -------------------------------------------------
  // Pasted logs are detected, matched against known failure signatures first
  // (instant, deterministic), otherwise distilled for review before sharing.
  var LOG_PATTERNS = [
    { re: /color metadata unavailable|realtime processing cannot be validated/i, kb: "realtime-standby" },
    { re: /HDR requires (PQ|BT\.2020)|HDR realtime and (masking|multi-frame processing) are not supported|unknown transfer functions are not supported|Dynamic HDR \(Dolby Vision/i, kb: "hdr-support" },
    { re: /rate limit exceeded|circuit breaker (open|half-open)|too many concurrent requests|"detail"\s*:\s*"Busy"|HTTP 503|HTTP 429/i, kb: "service-busy" },
    { re: /no detector loaded/i, kb: "object-masking" },
    { re: /cannot write to .*read-only|could not inject player script|access to the path .*index\.html.*denied/i, kb: "player-button-missing" },
    { re: /sha256 mismatch/i, kb: "model-sha256-mismatch" },
    { re: /checksum (mismatch|failed|did not match)|package .*checksum/i, kb: "install-checksum" },
    { re: /not supported.*abi|targetabi|abi.*mismatch/i, kb: "not-supported-abi" },
    { re: /azureexecutionprovider(?![\s\S]*cudaexecutionprovider)/i, kb: "gpu-on-cpu" },
    { re: /ai service unreachable|connection refused.*:5000|unable to connect.*(docker|:5000)|econnrefused.*5000/i, kb: "docker-unreachable" },
    { re: /missingmethodexception|typeloadexception/i, kb: "jellyfin-12" },
    { re: /invalid_graph|invalidgraph/i, kb: "models-self-host" },
    { re: /reshape.*(fp16|input)|invalid_argument.*onnx/i, kb: "onnx-reshape-fp16" },
    { re: /ffmpeg.*(exited|crash|code 1)|no such file.*ffmpeg/i, kb: "ffmpeg-crash" }
  ];
  function looksLikeLog(q) {
    var lines = q.split("\n");
    if (lines.length >= 3 && /\[(WRN|ERR|INF|WARN|ERROR|FTL)\]|\d{2}:\d{2}:\d{2}|Exception|Traceback/i.test(q)) return true;
    return q.length > 350 && /[\n{}[\]]/.test(q) && /error|exception|failed|denied|refused/i.test(q);
  }
  function matchLogPatterns(q) {
    var hits = [];
    for (var i = 0; i < LOG_PATTERNS.length && hits.length < 2; i++) {
      if (LOG_PATTERNS[i].re.test(q)) {
        var id = LOG_PATTERNS[i].kb;
        var entry = KB && KB.entries && KB.entries.filter(function (e) { return e.id === id; })[0];
        if (entry && hits.indexOf(entry) === -1) hits.push(entry);
      }
    }
    return hits;
  }
  // keep the interesting lines (errors first) and fit the Worker's question cap
  function distillLog(q) {
    var lines = q.split("\n");
    var bad = lines.filter(function (l) { return /\[(WRN|ERR|FTL|WARN|ERROR)\]|error|exception|failed|denied|refused|mismatch/i.test(l); });
    var picked = (bad.length ? bad : lines).slice(0, 18).join("\n");
    return picked.slice(0, 1500);
  }

  // --- GitHub issue links -------------------------------------------
  // "https://github.com/<this repo>/issues/75" (or "issue #75") in a message:
  // fetch the issue via GitHub's CORS-enabled API and analyze it - known log
  // signatures in the issue body answer instantly, everything else goes to the
  // AI with the issue content as context.
  function detectIssueRef(q) {
    var m = q.match(new RegExp("github\\.com/" + REPO.replace(/[/.]/g, "\\$&") + "/issues/(\\d+)", "i")) ||
            q.match(/\bissue\s*#?(\d+)\b/i) ||
            q.trim().match(/^#(\d+)$/);   // bare "#75" only as the whole message
    return m ? parseInt(m[1], 10) : null;
  }
  function fetchIssue(num, cb) {
    var api = "https://api.github.com/repos/" + REPO + "/issues/" + num;
    fetch(api).then(function (r) { if (!r.ok) throw r.status; return r.json(); })
      .then(function (issue) {
        if (!issue || !issue.title) { cb(null); return; }
        if (issue.comments > 0) {
          fetch(api + "/comments?per_page=2&sort=created&direction=desc")
            .then(function (r) { return r.ok ? r.json() : []; })
            .then(function (cs) { cb(issue, cs || []); })
            .catch(function () { cb(issue, []); });
        } else { cb(issue, []); }
      })
      .catch(function () { cb(null); });
  }
  function renderIssueCard(issue) {
    var state = issue.state === "open" ? "open" : "closed";
    return srcLabel("kb", "GitHub issue") +
      "<strong>#" + issue.number + " · " + state + " — " + esc(tools.redact(issue.title)) + "</strong>" +
      '<div class="hc-rel"><a href="' + esc(issue.html_url) + '" target="_blank" rel="noopener">View on GitHub</a></div>';
  }
  function issueDigest(issue, comments) {
    var out = "GITHUB ISSUE #" + issue.number + " (" + issue.state + "): " + issue.title + "\n" +
      String(issue.body || "").slice(0, 1000);
    (comments || []).forEach(function (c) {
      out += "\nCOMMENT by " + (c.user && c.user.login || "?") + ": " + String(c.body || "").slice(0, 450);
    });
    return out.slice(0, 1750);
  }

  // --- DOM refs ---
  var consoleEl = document.getElementById("home-console");
  var input = document.getElementById("hc-input");
  var sendBtn = document.getElementById("hc-send");
  var convo = document.getElementById("hc-convo");
  var suggest = document.getElementById("hc-suggest");
  var tools = window.ChatTools;
  var prepare = tools.attach(document.getElementById("hc-frame"), input, suggest);
  var sources = '<div class="hc-rel"><a href="status.html#known-issues">Known issues</a> · <a href="troubleshooting.html">Troubleshooting</a> · <a href="assets/support-kb.json">Support sources</a></div>';

  function activate() { consoleEl.classList.add("has-msgs"); }

  function addEl(html, who) {
    var d = document.createElement("div");
    d.className = "hc-msg hc-msg-" + who;
    d.innerHTML = html;
    convo.appendChild(d);
    reveal(d);
    return d;
  }
  // Start reading a long answer at its first line, not at its last one.
  function reveal(el) {
    el.scrollIntoView({ behavior: "smooth", block: el.offsetHeight > window.innerHeight * .6 ? "start" : "nearest" });
  }

  function srcLabel(kind, text) {
    return '<span class="hc-srclabel hc-src-' + kind + '">' + esc(text) + "</span>";
  }

  function relLinks(entry) {
    var bits = [];
    if (DOC_MAP[entry.id]) bits.push('<a href="' + DOC_MAP[entry.id] + '">Open docs</a>');
    if (entry.issues && entry.issues.length) {
      bits.push("Related: " + entry.issues.slice(0, 4).map(function (n) {
        return '<a href="https://github.com/' + REPO + "/issues/" + n + '" target="_blank" rel="noopener">#' + n + "</a>";
      }).join(" "));
    }
    return bits.length ? '<div class="hc-rel">' + bits.join(" &nbsp;·&nbsp; ") + "</div>" : "";
  }

  function renderKb(entry) {
    return srcLabel("kb", "Knowledge base") +
      "<strong>" + esc(entry.title) + "</strong><br>" + md(entry.answer) + (relLinks(entry) || sources);
  }
  function renderAi(answer) {
    return srcLabel("ai", "AI · check against the docs") + md(answer) + sources;
  }
  function renderError(reason) {
    return srcLabel("err", reason === "local" ? "Local only" : "Offline") +
      (reason === "local" ? "Your message stayed local. " : "The AI provider could not answer. ") +
      "Use Issue draft to review and copy a report, or check similar issues." + sources;
  }

  // A keyword match can miss the point, and the notes are in English. Offer the next step.
  function offer(el, query, label, others) {
    var more = document.createElement("div");
    more.className = "chat-more";
    function add(text, run) {
      var b = document.createElement("button");
      b.type = "button"; b.className = "hc-chip"; b.textContent = text;
      b.addEventListener("click", function () { if (!busy) run(b); });
      more.appendChild(b);
    }
    add(label || (tools.language(query, "en") === "de" ? "KI fragen, Antwort auf Deutsch" : "Not it? Ask the AI"), function (b) {
      b.remove();
      askAi(query);
    });
    (others || []).forEach(function (e) {
      add(e.title, function () { addEl(esc(e.title), "user"); addEl(renderKb(e), "bot"); });
    });
    el.appendChild(more);
  }
  function askAi(query) {
    busy = true; sendBtn.disabled = true;
    var t = typingEl();
    askWorker(query, function (answer, reason) {
      t.innerHTML = answer ? renderAi(answer) : renderError(reason);
      if (!answer) offer(t, query, reason === "local" ? "Ask the AI after all" : "Try again");
      reveal(t);
      finish();
    });
  }

  function typingEl() {
    return addEl(srcLabel("ai", "AI") + '<span class="hc-typing"><span></span><span></span><span></span></span>', "bot");
  }

  var busy = false;

  async function askWorker(query, cb) {
    var approved = await tools.review(query, "ai");
    if (!approved) { cb(null, "local"); return; }
    var language = tools.language(approved, navigator.language);
    fetch(WORKER, {
      credentials: "omit", signal: AbortSignal.timeout(30000),
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ question: approved, context: ("Reply in the user’s language (" + language + ").\n" + workerContext(approved)).slice(0, 5900) })
    })
      .then(function (r) { if (!r.ok) throw r.status; return r.json(); })
      .then(function (d) { cb(d && d.answer ? String(d.answer) : null); })
      .catch(function () { cb(null); });
  }

  // A KB answer needs a CONFIDENT match (a multi-word phrase hit, or several
  // keyword hits). Vague / off-topic / meta queries ("write in German", "hi",
  // "does it work with X") score low and go to the AI instead of returning an
  // irrelevant KB entry.
  var KB_MIN_SCORE = 6;
  function respond(query, local) {
    // 1) version questions -> answered live from the release feed (never stale)
    if (!local && window.upscalerReleaseInfo.versionQuestion(query) && !looksLikeLog(query)) {
      releasesReady.then(function () {
        addEl(srcLabel("kb", "GitHub Releases") + window.upscalerReleaseInfo.answer({ stable: LATEST, alpha: ALPHA }), "bot");
        finish();
      });
      return;
    }
    // 2) GitHub issue link/reference -> fetch it and analyze
    var issueNum = local || looksLikeLog(query) ? null : detectIssueRef(query);
    if (issueNum) {
      var ti = typingEl();
      fetchIssue(issueNum, function (issue, comments) {
        if (!issue) {
          ti.innerHTML = srcLabel("err", "Not found") +
            "I couldn't load issue #" + issueNum + " from GitHub (it may not exist, or the API rate limit is reached). " +
            '<a href="https://github.com/' + REPO + '/issues/' + issueNum + '" target="_blank" rel="noopener">Try opening it directly</a>.';
          finish();
          return;
        }
        ti.innerHTML = renderIssueCard(issue);
        var issueText = issue.title + "\n" + String(issue.body || "");
        var kbHits = matchLogPatterns(issueText);
        var extra = query.replace(/https?:\/\/\S+/g, " ").replace(/\bissue\s*#?\d+\b/ig, " ").trim();
        if (kbHits.length && extra.length < 12) {
          // the issue body carries a known failure signature and the user asked
          // nothing beyond the link -> answer deterministically from the KB.
          kbHits.forEach(function (e) { addEl(renderKb(e), "bot"); });
          finish();
          return;
        }
        var t2 = typingEl();
        var q2 = "Help with this GitHub issue of the plugin. Explain the problem and the fix." +
          (extra ? " The user also asks: " + extra.slice(0, 220) : "") + "\n\n" + issueDigest(issue, comments);
        askWorker(q2, function (answer, reason) {
          if (answer) { t2.innerHTML = renderAi(answer); }
          else { t2.innerHTML = renderError(reason); }
          reveal(t2);
          finish();
        });
      });
      return;
    }
    // 2b) pasted /doctor, /status, /gpu-verify JSON or a log with known signatures -> a deterministic
    // diagnosis built from the paste itself (support-diagnose.js), plus the matching KB steps. The
    // local LOG_PATTERNS below stay as the fallback when that script did not load.
    var dx = window.SupportDiagnose && window.SupportDiagnose.analyze(query, KB, LATEST);
    if (dx) {
      addEl(srcLabel("kb", "Diagnosis") + md(dx.markdown) + sources, "bot");
      dx.entries.slice(0, 2).forEach(function (e) { addEl(renderKb(e), "bot"); });
      finish();
      return;
    }
    // 3) pasted log -> match known failure signatures first (instant, exact)
    if (local || looksLikeLog(query)) {
      var logHits = matchLogPatterns(query);
      if (logHits.length) {
        var html = srcLabel("kb", "Log analysis") +
          "<strong>Found " + (logHits.length === 1 ? "a known signature" : logHits.length + " known signatures") + " in your log:</strong>";
        addEl(html, "bot");
        logHits.forEach(function (e) { addEl(renderKb(e), "bot"); });
        finish();
        return;
      }
      // unknown log -> distill the interesting lines and let the AI analyze it
      var tl = typingEl();
      var distilled = !looksLikeLog(query) && !/[\n{}[\]]/.test(query) ? query.slice(0, 3900) : "Analyze this Jellyfin AI Upscaler log excerpt. Identify the problem and give a concrete fix:\n" + distillLog(query);
      askWorker(distilled, function (answer, reason) {
        if (answer) { tl.innerHTML = renderAi(answer); }
        else { tl.innerHTML = renderError(reason); }
        reveal(tl);
        finish();
      });
      return;
    }
    // 4) confident KB hit -> answer immediately from the knowledge base.
    var hits = search(query);
    if (hits.length && (hits[0].s >= KB_MIN_SCORE || hits[0].e.id === "native-setup") && KB) {
      var others = hits.slice(1, 3).filter(function (h) { return h.s >= KB_MIN_SCORE; }).map(function (h) { return h.e; });
      offer(addEl(renderKb(hits[0].e), "bot"), query, "", others);
      finish();
      return;
    }
    // 4b) a specific importable-model name (no KB hit) -> answer from the
    // OpenModelDB catalog directly. Threshold 8 = a distinctly model-shaped
    // token ("ultrasharpv2", "animejanai"), so generic wording still reaches
    // the AI with the catalog excerpt as context instead.
    var importHits = searchImport(query, 2);
    if (importHits.length && importHits[0].s >= 8) {
      importHits.forEach(function (h) { addEl(renderImportHit(h.m), "bot"); });
      finish();
      return;
    }
    // 5) otherwise ask the Worker (LLM), graceful fallback on failure.
    askAi(query);
  }

  function finish() { busy = false; sendBtn.disabled = false; }

  function submit(query) {
    if (!query || !query.trim() || busy) return;
    var request = prepare(query), q = request.text;
    if (!q) return;
    busy = true; sendBtn.disabled = true;
    activate();
    addEl(esc(q.length > 400 ? q.slice(0, 400) + "\u2026 (" + q.length + " characters pasted)" : q), "user");
    input.value = "";
    input.style.height = "";                    // collapse an expanded log box
    form.classList.remove("hc-multiline", "hc-long");      // regardless of send path
    setTimeout(function () { respond(q, request.local); }, 120);
  }

  // --- wire events ---
  form.addEventListener("submit", function (e) {
    e.preventDefault();
    submit(input.value);
  });

  // textarea behaviour: Enter sends, Shift+Enter = newline (for pasting logs).
  // While typing normally the field stays a fixed single line (exactly like the
  // old <input>); it only expands when the content actually contains newlines
  // (a pasted log). Keying growth off the CONTENT - not off measured heights -
  // avoids feedback loops (style changes -> new height -> class flips back).
  function autoGrow() {
    var multi = input.value.indexOf("\n") !== -1;
    // A dictated or long question wraps. The form width does not change with the class.
    var long = !multi && input.value.length > form.clientWidth / 16;
    form.classList.toggle("hc-multiline", multi);
    form.classList.toggle("hc-long", long);
    if (multi || long) {
      input.style.height = "auto";
      input.style.height = Math.min(input.scrollHeight, 180) + "px";
    } else {
      input.style.height = ""; // back to the CSS single-line height
    }
  }
  input.addEventListener("input", autoGrow);
  input.addEventListener("keydown", function (e) {
    if (e.key === "Enter" && !e.shiftKey && !e.isComposing) {
      e.preventDefault();
      submit(input.value);
      input.style.height = "";
      form.classList.remove("hc-multiline", "hc-long");
    }
  });

  suggest.addEventListener("click", function (e) {
    var chip = e.target.closest && e.target.closest(".hc-chip");
    if (chip) submit(chip.textContent);
  });

  // --- load KB ---
  fetch("assets/support-kb.json", { cache: "no-cache" })
    .then(function (r) { return r.json(); })
    .then(function (d) { KB = d; })
    .catch(function () { KB = null; });
})();
