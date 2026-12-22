/* Support diagnostics for the homepage console (home-chat.js). No DOM access, no network: pure
 * functions over the pasted text.
 *
 * What it reads
 *   - the JSON the AI service prints for /doctor, /status, /gpu-verify and /health
 *   - log excerpts: the rules in log-rules.js name the cause, the place and the steps
 *
 * Why: users paste what they have and want to know what to do. The answer therefore names one
 * main problem with the log line that proves it, numbered steps and a check. Consequences of that
 * problem are not listed as problems of their own, and harmless messages are called harmless.
 *
 * Usage: window.SupportDiagnose.analyze(text, kb, latest, language)
 *          -> null | { kind, markdown, entries, facts, known, rules }
 *   kb       the parsed support-kb.json ({entries:[{id,title,...}]}), or null
 *   latest   {version:"1.8.3.43"} from the live feed, or null (then no update hint is given)
 *   language "de" for a German answer, anything else gives English
 *   known    false = it is a log, but no rule matched. The caller can then ask the AI.
 */
(function () {
  "use strict";

  var LOG = window.LogRules;   // log-rules.js, loaded before this file
  var MAX_TEXT = 100000;     // never run regexes over more than this
  var MAX_ITEMS = 6;         // findings shown from a JSON report
  var MAX_ENTRIES = 3;       // KB entries handed back

  // /doctor checks -> the KB entry that explains them
  var CHECK_KB = {
    gpu_device_access: "gpu-device-not-available", gpu_provider_active: "gpu-device-not-available",
    device_passthrough: "gpu-on-cpu", onnx_provider_pkg: "gpu-on-cpu", api_token: "api-token"
  };
  // Order matters: the specific cause first, the generic "driver mismatch" advice last.
  var CHECK_PRIORITY = { gpu_device_access: 0, device_passthrough: 1, onnx_provider_pkg: 2, gpu_provider_active: 8 };

  var GPU_EP = /(CUDA|Tensorrt|OpenVINO|ROCM|MIGraphX|CoreML|Dml)ExecutionProvider/;

  function clip(s, n) { s = String(s == null ? "" : s).replace(/\s+/g, " ").trim(); return s.length > n ? s.slice(0, n - 1) + "…" : s; }
  function byId(kb, id) {
    var list = kb && kb.entries; if (!list) return null;
    for (var i = 0; i < list.length; i++) if (list[i].id === id) return list[i];
    return null;
  }
  function addEntry(out, kb, id) {
    var e = byId(kb, id);
    if (e && out.indexOf(e) === -1 && out.length < MAX_ENTRIES) out.push(e);
  }

  // ---- facts taken from the text itself ---------------------------------------------------
  function gidFrom(text) {
    var m = /belongs to GID\s*\[?\s*(\d+)/i.exec(text) || /owned by GID\s*\[?\s*(\d+)/i.exec(text) ||
            /group_add:\s*\[\s*\\?"(\d+)\\?"/i.exec(text) || /gid=(\d+)[^\n]*accessible=False/i.exec(text);
    return m ? m[1] : null;
  }
  function parseVersion(v) { var p = String(v).split("."), o = []; for (var i = 0; i < p.length; i++) o.push(parseInt(p[i], 10) || 0); return o; }
  function olderThan(a, b) {
    var x = parseVersion(a), y = parseVersion(b);
    for (var i = 0; i < Math.max(x.length, y.length); i++) { var d = (x[i] || 0) - (y[i] || 0); if (d !== 0) return d < 0; }
    return false;
  }
  function installedVersion(text, obj) {
    if (obj && typeof obj.version === "string" && /^1\.\d+\.\d+\.\d+$/.test(obj.version)) return obj.version;
    var all = String(text).match(/\bv?1\.\d+\.\d+\.\d+\b/g) || [], best = null;
    for (var i = 0; i < all.length; i++) { var v = all[i].replace(/^v/, ""); if (!best || olderThan(best, v)) best = v; }
    return best;   // the newest version mentioned = the one actually installed
  }
  function versionHint(version, latest, de) {
    if (!version || !latest || !latest.version || !olderThan(version, latest.version)) return "";
    return de ? "\n\n**Neuere Version verfügbar:** Dein Text zeigt v" + version + ", aktuell ist v" + latest.version +
        ". Zuerst aktualisieren: im Jellyfin-Dashboard unter Plugins → Katalog, danach Jellyfin neu starten. Für Docker `docker compose pull`, dann `docker compose up -d`. Vielleicht ist der Fehler damit schon behoben."
      : "\n\n**Newer version available:** your paste shows v" + version + ", the latest release is v" + latest.version +
        ". Update first: Jellyfin Dashboard → Plugins → Catalog, then restart Jellyfin. For Docker `docker compose pull`, then `docker compose up -d`. The problem may already be fixed.";
  }

  // ---- JSON reports -----------------------------------------------------------------------
  function parseJson(text) {
    var t = String(text).trim();
    try { var whole = JSON.parse(t); if (whole && typeof whole === "object") return whole; } catch (e) { /* maybe wrapped in a prompt */ }
    var a = t.indexOf("{"), b = t.lastIndexOf("}");
    if (a !== -1 && b > a) { try { var o = JSON.parse(t.slice(a, b + 1)); if (o && typeof o === "object") return o; } catch (e2) { /* not JSON */ } }
    return null;
  }
  function kindOf(o) {
    if (Array.isArray(o.checks) && o.checks.length && o.checks[0] && o.checks[0].check !== undefined) return "doctor";
    if ("onnx_providers" in o || ("active_providers" in o && "gpu_requested" in o)) return "gpu-verify";
    if (o.status === "running" && ("using_gpu" in o || "available_providers" in o)) return "status";
    if ("circuit_open" in o || ("model_loaded" in o && "status" in o)) return "health";
    return null;
  }

  function fromDoctor(o, kb, out) {
    var bad = o.checks.filter(function (c) { return c && c.status && c.status !== "ok"; });
    var facts = { gid: null };
    var md;
    if (!bad.length) {
      md = "**/doctor: all checks passed** (overall: " + clip(o.overall || "ok", 10) + "). No problems found in this report. " +
        "If something still misbehaves, send the log lines around the error.";
    } else {
      bad.sort(function (x, y) {
        var px = CHECK_PRIORITY[x.check] != null ? CHECK_PRIORITY[x.check] : 5, py = CHECK_PRIORITY[y.check] != null ? CHECK_PRIORITY[y.check] : 5;
        return px - py;
      });
      md = "**/doctor found " + bad.length + (bad.length === 1 ? " problem" : " problems") + " (overall: " + clip(o.overall || "?", 10) + "):**";
      bad.slice(0, MAX_ITEMS).forEach(function (c) {
        md += "\n- **" + (c.status === "fail" ? "fail" : "warn") + " · `" + clip(c.check, 40) + "`** - " + clip(c.detail, 220) +
          (c.fix ? "\n  **Fix:** " + clip(c.fix, 420) : "");
        if (!facts.gid) facts.gid = gidFrom((c.detail || "") + " " + (c.fix || ""));
        if (CHECK_KB[c.check]) addEntry(out, kb, CHECK_KB[c.check]);
      });
      if (bad.length > MAX_ITEMS) md += "\n- … and " + (bad.length - MAX_ITEMS) + " more";
    }
    return { markdown: md, facts: facts };
  }

  function fromStatus(o, kb, out) {
    var facts = { gid: null }, md;
    var providers = (o.available_providers || []).join(", ");
    if (o.using_gpu === false) {
      md = "**The service reports it is NOT using the GPU** (providers: " + clip(providers || "none", 120) + ").";
      if (o.gpu_unavailable_reason) {
        md += "\n**Reason from the service:** " + clip(o.gpu_unavailable_reason, 520);
        facts.gid = gidFrom(o.gpu_unavailable_reason);
        addEntry(out, kb, "gpu-device-not-available");
      } else if (!GPU_EP.test(providers)) {
        md += "\nNo GPU provider is present at all: this is the CPU image or the wrong/old image, not a permission problem.";
        addEntry(out, kb, "gpu-on-cpu");
      } else {
        md += "\nA GPU provider exists but nothing reports why it is unused. Open `/doctor` and paste it here.";
        addEntry(out, kb, "setup-doctor");
      }
    } else if (o.using_gpu === true) {
      md = "**The service reports it is using the GPU** (providers: " + clip(providers, 120) + "). Nothing wrong in this report; if it is slow, check the model (`/models`) and `/gpu-verify`.";
    } else {
      md = "This `/status` report does not say whether the GPU is used. Paste `/doctor` for a full check.";
      addEntry(out, kb, "setup-doctor");
    }
    return { markdown: md, facts: facts };
  }

  function fromGpuVerify(o, kb, out) {
    var facts = { gid: null }, md = "", findings = [];
    var avail = (o.onnx_providers || []).join(", "), active = (o.active_providers || []).join(", ");
    var nodes = Array.isArray(o.render_nodes) ? o.render_nodes : [];
    var locked = nodes.filter(function (n) { return n && n.accessible === false; });
    if (locked.length) {
      facts.gid = locked[0].gid != null ? String(locked[0].gid) : null;
      findings.push("`" + clip(locked[0].path, 60) + "` exists but this container user cannot open it (owner group ID **" + clip(locked[0].gid, 10) + "**). " +
        "**Fix:** use the host's numeric ID - compose `group_add: [\"" + clip(locked[0].gid, 10) + "\"]` (or `--group-add " + clip(locked[0].gid, 10) + "`), then recreate the container. `group_add: render` does not work: the name resolves to a different ID inside the container.");
      addEntry(out, kb, "gpu-device-not-available");
    }
    if (avail && !GPU_EP.test(avail)) {
      findings.push("Only CPU/Azure providers exist (" + clip(avail, 100) + "): this is the CPU image or a wrong/old image, not a permission problem. Pull `docker7-intel` / `docker7-amd` / `docker7` and recreate.");
      addEntry(out, kb, "gpu-on-cpu");
    } else if (avail && o.using_gpu === false && !locked.length) {
      findings.push("A GPU provider exists (" + clip(avail, 100) + ") but is not active (active: " + clip(active || "none", 100) + "). " + (o.gpu_unavailable_reason ? "Reason: " + clip(o.gpu_unavailable_reason, 400) : "The GPU runtime failed to start: check the host driver and `docker logs`, and paste `/doctor`."));
      if (o.gpu_unavailable_reason) facts.gid = facts.gid || gidFrom(o.gpu_unavailable_reason);
      addEntry(out, kb, o.gpu_unavailable_reason ? "gpu-device-not-available" : "gpu-on-cpu");
    }
    if (!findings.length) {
      md = o.using_gpu === true ? "**/gpu-verify: the GPU is in use** (active: " + clip(active, 120) + "). Nothing wrong in this report."
                                : "**/gpu-verify shows no clear fault.** Paste `/doctor` for a full check.";
      if (o.using_gpu !== true) addEntry(out, kb, "setup-doctor");
    } else {
      md = "**/gpu-verify analysis:**" + findings.slice(0, MAX_ITEMS).map(function (f) { return "\n- " + f; }).join("");
    }
    return { markdown: md, facts: facts };
  }

  function fromHealth(o, kb, out) {
    if (o.circuit_open) {
      addEntry(out, kb, "service-busy");
      return { markdown: "**The circuit breaker is open** (status: " + clip(o.status, 20) + "): after repeated failures the service refuses work for a short cooldown (about 10 s) and recovers on its own. " +
        "If it keeps reopening, look at the service log for the error that causes the failures.", facts: { gid: null } };
    }
    return { markdown: "**/health: the service is " + clip(o.status || "ok", 20) + "** (model loaded: " + (o.model_loaded ? "yes" : "no") + "). Nothing wrong in this report.", facts: { gid: null } };
  }

  // ---- log text ---------------------------------------------------------------------------
  var LOG_LINE = /\[(?:WRN|ERR|INF|DBG|FTL|WARN|WARNING|ERROR|INFO|FATAL)\]|\|\s*(?:INFO|WARNING|ERROR|CRITICAL)\s*\||\d{2}:\d{2}:\d{2}|^\s+at \S+\(|Traceback|\w(?:Exception|Error)\b/;
  var BAD_LINE = /\[(?:WRN|ERR|FTL|WARN|WARNING|ERROR|FATAL|CRITICAL)\]|\|\s*(?:WARNING|ERROR|CRITICAL)\s*\||\berrors?\b|exception|\bfail(?:ed|ure)?\b|denied|refused|mismatch|traceback|\bfatal\b/i;
  var WORDS = {
    en: { known: "Problem", where: "Where", cause: "Cause", proof: "Proof in your log", steps: "Do this", check: "Then check",
      more: "Also found", harmless: "No blocking error", works: "Works", times: "times",
      unknown: "This error is not in the list of known problems.", first: "First suspicious line", next: "The AI can look at the filtered excerpt. Read it before you send it.",
      clean: "This excerpt contains no error.",
      cleanSteps: ["Repeat what goes wrong, then copy the log right away.", "AI service: `docker logs --tail 200 <container>`.", "Jellyfin: Dashboard → Logs, newest file.", "Player problems: press F12 in the browser and copy the lines with `AI Upscaler`."] },
    de: { known: "Problem", where: "Wo", cause: "Ursache", proof: "Beweis in deinem Log", steps: "Das musst du tun", check: "Danach prüfen",
      more: "Außerdem gefunden", harmless: "Kein blockierender Fehler", works: "Funktioniert", times: "mal",
      unknown: "Dieser Fehler steht nicht in der Liste der bekannten Probleme.", first: "Erste auffällige Zeile", next: "Die KI kann sich den gefilterten Ausschnitt ansehen. Lies ihn vor dem Senden durch.",
      clean: "In diesem Ausschnitt steht kein Fehler.",
      cleanSteps: ["Den Fehler noch einmal auslösen und direkt danach das Log kopieren.", "KI-Dienst: `docker logs --tail 200 <container>`.", "Jellyfin: Dashboard → Protokolle, neueste Datei.", "Probleme im Player: im Browser F12 drücken und die Zeilen mit `AI Upscaler` kopieren."] }
  };
  // Long lines are cut around the end of the match, because the prefix is only time and file names.
  function quote(line, end) {
    line = String(line).trim();
    if (line.length > 260 && end > 240) line = "…" + line.slice(Math.max(0, Math.min(end, line.length) - 220));
    return "```\n" + clip(line, 260).replace(/`/g, "'") + "\n```";
  }
  // The match can start lines earlier ("EP Error … openvino"): the line it ends in names the fault.
  function lineAt(text, m) {
    var end = m.index + m[0].replace(/\s+$/, "").length, a = text.lastIndexOf("\n", Math.max(0, end - 1)) + 1, b = text.indexOf("\n", end);
    return { text: text.slice(a, b === -1 ? text.length : b), end: end - a };
  }
  function gidStep(gid, de) {
    if (gid) return de ? "Dein Log nennt die Nummer schon: **" + gid + "**. In der Compose-Datei beim KI-Dienst eintragen: `group_add: [\"" + gid + "\"]` (oder `docker run --group-add " + gid + "`)."
      : "Your log already names the number: **" + gid + "**. Add it to the AI service in compose: `group_add: [\"" + gid + "\"]` (or `docker run --group-add " + gid + "`).";
    return de ? "Auf dem Host `stat -c '%g' /dev/dri/renderD128` ausführen und die Nummer beim KI-Dienst eintragen: `group_add: [\"<Nummer>\"]`."
      : "Run `stat -c '%g' /dev/dri/renderD128` on the host and add the number to the AI service: `group_add: [\"<number>\"]`.";
  }
  function findRules(text) {
    var found = [], hidden = {};
    LOG.rules.forEach(function (rule) {
      var m = rule.re.exec(text);
      if (m) found.push({ rule: rule, line: lineAt(text, m), at: m.index });
    });
    found.forEach(function (f) { if (!hidden[f.rule.id]) (f.rule.hides || []).forEach(function (id) { hidden[id] = true; }); });
    return found.filter(function (f) { return !hidden[f.rule.id]; });
  }
  function working(text, w) {
    var m = /GPU inference verification passed \((\w+?)(?:ExecutionProvider|ComputeProvider)?\)|GPU acceleration active: (\w+?)(?:ExecutionProvider|ComputeProvider)?\b/.exec(text);
    return m ? "\n**" + w.works + ":** GPU, " + (m[1] || m[2]) : "";
  }
  function fromLog(text, kb, out, lang) {
    var de = lang === "de", w = WORDS[de ? "de" : "en"], gid = gidFrom(text), facts = { gid: gid };
    var found = findRules(text), bad = found.filter(function (f) { return !f.rule.ok; }), fine = found.filter(function (f) { return f.rule.ok; });
    function words(rule) { return de ? rule.de : rule.en; }
    function pick(o) { return de ? o.de : o.en; }
    if (bad.length) {
      var top = bad[0], t = words(top.rule);
      var md = "**" + w.known + ": " + t[0] + "**\n**" + w.where + ":** " + pick(LOG.areas[top.rule.at]) +
        "\n**" + w.cause + ":** " + t[1] + "\n**" + w.proof + ":**" + quote(top.line.text, top.line.end) + "**" + w.steps + ":**";
      t[2].forEach(function (step, i) { md += "\n" + (i + 1) + ". " + (step === "{gidstep}" ? gidStep(gid, de) : step); });
      if (top.rule.check) md += "\n**" + w.check + ":** " + pick(LOG.checks[top.rule.check]);
      var rest = bad.slice(1, 4).concat(fine.slice(0, 1));
      if (rest.length) md += "\n\n**" + w.more + ":**" + rest.map(function (f) { return "\n- " + words(f.rule)[0] + (f.rule.ok ? " " + words(f.rule)[1] : f.rule.de && words(f.rule)[2][0].indexOf("{") < 0 ? " " + words(f.rule)[2][0] : ""); }).join("");
      md += working(text, w);
      bad.forEach(function (f) { addEntry(out, kb, f.rule.kb); });
      return { markdown: md, facts: facts, known: true, rules: found.map(function (f) { return f.rule.id; }) };
    }
    var lines = text.split("\n"), logs = lines.filter(function (l) { return LOG_LINE.test(l); });
    if (fine.length) {
      return { markdown: "**" + w.harmless + "**" + fine.map(function (f) { return "\n- " + words(f.rule)[0] + " " + words(f.rule)[1]; }).join("") + working(text, w),
        facts: facts, known: true, rules: fine.map(function (f) { return f.rule.id; }) };
    }
    if (logs.length < 2 && !/Traceback|\w(?:Exception|Error)\b.*[:\n]/.test(text)) return null;       // a question, not a log
    var first = lines.filter(function (l) { return BAD_LINE.test(l); })[0];
    if (first) return { markdown: "**" + w.unknown + "**\n**" + w.first + ":**" + quote(first) + w.next, facts: facts, known: false, rules: [] };
    addEntry(out, kb, "setup-doctor");
    return { markdown: "**" + w.clean + "**" + working(text, w) + w.cleanSteps.map(function (s, i) { return "\n" + (i + 1) + ". " + s; }).join(""), facts: facts, known: true, rules: [] };
  }

  // The language of the person, not of the log: pasted lines are always English.
  function human(text) {
    return String(text).split("\n").filter(function (l) { return l.length < 400 && !LOG_LINE.test(l) && !BAD_LINE.test(l) && !/[{}\[\]|=]/.test(l); }).join("\n");
  }

  function analyze(text, kb, latest, lang) {
    if (typeof text !== "string") return null;
    text = text.slice(0, MAX_TEXT);
    if (text.trim().length < 8) return null;
    var out = [], res = null, obj = parseJson(text), kind = obj ? kindOf(obj) : null;
    if (kind === "doctor") res = fromDoctor(obj, kb, out);
    else if (kind === "status") res = fromStatus(obj, kb, out);
    else if (kind === "gpu-verify") res = fromGpuVerify(obj, kb, out);
    else if (kind === "health") res = fromHealth(obj, kb, out);
    else { kind = "log"; res = fromLog(text, kb, out, lang); }
    if (!res) return null;
    // A report names the failing check. The matching rule turns that into steps in the user's language.
    if (kind !== "log") {
      var faults = kind === "doctor" ? obj.checks.filter(function (c) { return c && c.status && c.status !== "ok"; }).map(function (c) { return c.detail + "\n" + c.fix; }).join("\n") : String(obj.gpu_unavailable_reason || "");
      var hit = findRules(faults).filter(function (f) { return !f.rule.ok; })[0];
      if (hit) {
        var steps = fromLog(faults, kb, out, lang);
        res.markdown = steps.markdown + "\n\n" + res.markdown;
      }
      res.known = true;
    }
    return { kind: kind, markdown: res.markdown + versionHint(installedVersion(text, obj), latest, lang === "de"), entries: out,
      facts: res.facts || { gid: null }, known: res.known !== false, rules: res.rules || [] };
  }

  function signatureEntryIds() {
    var ids = ["setup-doctor"], k;
    LOG.rules.forEach(function (r) { if (ids.indexOf(r.kb) === -1) ids.push(r.kb); });
    for (k in CHECK_KB) if (ids.indexOf(CHECK_KB[k]) === -1) ids.push(CHECK_KB[k]);
    return ids;
  }

  window.SupportDiagnose = { analyze: analyze, human: human, signatureEntryIds: signatureEntryIds };
})();
