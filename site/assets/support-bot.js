/* Support Assistant — client-side, no backend, no API key.
 * KB answers from site/assets/support-kb.json + LIVE GitHub Issues search
 * (public, CORS-enabled api.github.com — no token). Self-contained: injects
 * its own CSS + DOM. Loaded site-wide via nav.js.
 * Features: KB keyword match, reviewed GitHub issue search, local issue draft,
 * per-topic docs deep-links, code-copy buttons, typing indicator,
 * in-memory conversation, 8-language UI (answers stay English).
 */
(function () {
  "use strict";
  if (window.__supportBotLoaded) return;
  window.__supportBotLoaded = true;

  // Homepage has its own big inline console (#home-console) — no floating bubble there.
  if (document.getElementById("home-console")) return;

  var REPO = "Kuschel-code/JellyfinUpscalerPlugin";
  var tools, prepare;
  var sources = '<div class="sb-rel"><a href="status.html#known-issues">Known issues</a> · <a href="troubleshooting.html">Troubleshooting</a> · <a href="assets/support-kb.json">Support sources</a></div>';
  var KB = null;

  // Load release facts only when the visitor opens the assistant.
  var LATEST = null, ALPHA = null, releasesReady;
  function loadReleases() {
    if (window.upscalerReleases) return window.upscalerReleases;
    return new Promise(function (resolve) {
      var script = document.createElement("script");
      script.src = "assets/releases.js";
      script.onload = function () { resolve(window.upscalerReleases); };
      script.onerror = function () { resolve(null); };
      document.head.appendChild(script);
    });
  }
  function currentFacts() {
    return tools.facts(LATEST, ALPHA) +
      "- Importable community models: models-import.html lists OpenModelDB models. Import them on the plugin config page, card 'Import Community Model'.\n\n";
  }

  // Optional Claude Haiku fallback. Leave "" to keep the bot fully client-side
  // (KB + live GitHub search only). Set this to your Cloudflare Worker URL to let
  // Haiku answer questions the KB can't. The Anthropic API key lives ONLY as the
  // Worker secret ANTHROPIC_API_KEY — never here, never in the repo. Deploy guide:
  // support-worker/README.md
  var HAIKU_ENDPOINT = "https://upscaler-support-chat.weltraumaffe02.workers.dev";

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

  var I18N = {
    en: { name: "English", title: "Support Assistant", sub: "answers from every past issue", placeholder: "Describe your problem...", ask: "Ask", intro: "Hi! I answer from every support topic we've handled, and I can search all GitHub issues live. Ask about install errors, GPU not used, Docker/NAS setup, API tokens, models, and more.", common: "Common topics:", related: "Related:", seeAlso: "See also:", noMatch: "No quick match in our topics — searching GitHub...", openIssue: "Open a GitHub issue", note: "", searchAll: "🔎 Search all GitHub issues", searching: "Searching GitHub...", ghFound: "Matching issues on GitHub:", ghNone: "No matching issues on GitHub.", ghError: "GitHub search is busy (rate limit) — try again shortly.", openDocs: "📖 Docs", copy: "Copy", copied: "Copied!", prefill: "Open a pre-filled issue", aiThinking: "Thinking…", aiError: "AI assistant unavailable right now — searching GitHub instead.", aiBadge: "AI" },
    de: { name: "Deutsch", title: "Support-Assistent", sub: "Antworten aus allen bisherigen Issues", placeholder: "Beschreibe dein Problem...", ask: "Fragen", intro: "Hi! Ich antworte aus allen bisherigen Support-Themen und kann alle GitHub-Issues live durchsuchen. Frag zu Installationsfehlern, GPU wird nicht genutzt, Docker/NAS-Setup, API-Tokens, Modellen und mehr.", common: "Häufige Themen:", related: "Verwandt:", seeAlso: "Siehe auch:", noMatch: "Kein schneller Treffer in unseren Themen — durchsuche GitHub...", openIssue: "GitHub-Issue öffnen", note: "(Antworten sind aus Genauigkeitsgründen auf Englisch.)", searchAll: "🔎 Alle GitHub-Issues durchsuchen", searching: "Durchsuche GitHub...", ghFound: "Passende Issues auf GitHub:", ghNone: "Keine passenden Issues auf GitHub.", ghError: "GitHub-Suche ausgelastet (Rate-Limit) — gleich nochmal versuchen.", openDocs: "📖 Doku", copy: "Kopieren", copied: "Kopiert!", prefill: "Vorausgefülltes Issue öffnen", aiThinking: "Denke nach…", aiError: "KI-Assistent gerade nicht erreichbar — durchsuche stattdessen GitHub.", aiBadge: "KI" },
    es: { name: "Español", title: "Asistente de soporte", sub: "respuestas de cada incidencia anterior", placeholder: "Describe tu problema...", ask: "Preguntar", intro: "¡Hola! Respondo de todos los temas tratados y puedo buscar en todas las incidencias de GitHub en vivo. Pregunta por errores de instalación, GPU no usada, Docker/NAS, tokens de API, modelos y más.", common: "Temas frecuentes:", related: "Relacionado:", seeAlso: "Ver también:", noMatch: "Sin coincidencia rápida — buscando en GitHub...", openIssue: "Abrir incidencia en GitHub", note: "(Las respuestas están en inglés por precisión.)", searchAll: "🔎 Buscar en todas las incidencias de GitHub", searching: "Buscando en GitHub...", ghFound: "Incidencias coincidentes en GitHub:", ghNone: "Sin incidencias coincidentes en GitHub.", ghError: "Búsqueda de GitHub saturada (límite) — reintenta en un momento.", openDocs: "📖 Docs", copy: "Copiar", copied: "¡Copiado!", prefill: "Abrir incidencia precompletada" },
    fr: { name: "Français", title: "Assistant de support", sub: "réponses tirées de tous les tickets passés", placeholder: "Décrivez votre problème...", ask: "Demander", intro: "Bonjour ! Je réponds à partir de tous les sujets traités et je peux chercher dans tous les tickets GitHub en direct. Posez vos questions : erreurs d'installation, GPU non utilisé, Docker/NAS, jetons API, modèles, etc.", common: "Sujets fréquents :", related: "Connexe :", seeAlso: "Voir aussi :", noMatch: "Pas de correspondance rapide — recherche sur GitHub...", openIssue: "Ouvrir un ticket GitHub", note: "(Les réponses sont en anglais par souci de précision.)", searchAll: "🔎 Rechercher dans tous les tickets GitHub", searching: "Recherche sur GitHub...", ghFound: "Tickets correspondants sur GitHub :", ghNone: "Aucun ticket correspondant sur GitHub.", ghError: "Recherche GitHub saturée (limite) — réessayez bientôt.", openDocs: "📖 Docs", copy: "Copier", copied: "Copié !", prefill: "Ouvrir un ticket pré-rempli" },
    it: { name: "Italiano", title: "Assistente di supporto", sub: "risposte da ogni problema precedente", placeholder: "Descrivi il tuo problema...", ask: "Chiedi", intro: "Ciao! Rispondo da tutti gli argomenti trattati e posso cercare in tutte le issue GitHub in tempo reale. Chiedi di errori di installazione, GPU non usata, Docker/NAS, token API, modelli e altro.", common: "Argomenti comuni:", related: "Correlato:", seeAlso: "Vedi anche:", noMatch: "Nessuna corrispondenza rapida — ricerca su GitHub...", openIssue: "Apri una issue su GitHub", note: "(Le risposte sono in inglese per precisione.)", searchAll: "🔎 Cerca in tutte le issue GitHub", searching: "Ricerca su GitHub...", ghFound: "Issue corrispondenti su GitHub:", ghNone: "Nessuna issue corrispondente su GitHub.", ghError: "Ricerca GitHub occupata (limite) — riprova tra poco.", openDocs: "📖 Docs", copy: "Copia", copied: "Copiato!", prefill: "Apri una issue precompilata" },
    pt: { name: "Português", title: "Assistente de suporte", sub: "respostas de todos os problemas anteriores", placeholder: "Descreva o seu problema...", ask: "Perguntar", intro: "Olá! Respondo de todos os tópicos tratados e posso pesquisar todos os issues do GitHub ao vivo. Pergunte sobre erros de instalação, GPU não usada, Docker/NAS, tokens de API, modelos e mais.", common: "Tópicos comuns:", related: "Relacionado:", seeAlso: "Ver também:", noMatch: "Sem correspondência rápida — a pesquisar no GitHub...", openIssue: "Abrir issue no GitHub", note: "(As respostas estão em inglês por precisão.)", searchAll: "🔎 Pesquisar em todos os issues do GitHub", searching: "A pesquisar no GitHub...", ghFound: "Issues correspondentes no GitHub:", ghNone: "Nenhum issue correspondente no GitHub.", ghError: "Pesquisa do GitHub ocupada (limite) — tente novamente em breve.", openDocs: "📖 Docs", copy: "Copiar", copied: "Copiado!", prefill: "Abrir issue pré-preenchido" },
    nl: { name: "Nederlands", title: "Support-assistent", sub: "antwoorden uit elk eerder probleem", placeholder: "Beschrijf je probleem...", ask: "Vraag", intro: "Hoi! Ik antwoord vanuit alle eerdere onderwerpen en kan alle GitHub-issues live doorzoeken. Vraag over installatiefouten, GPU niet gebruikt, Docker/NAS, API-tokens, modellen en meer.", common: "Veelvoorkomende onderwerpen:", related: "Gerelateerd:", seeAlso: "Zie ook:", noMatch: "Geen snelle match — GitHub doorzoeken...", openIssue: "GitHub-issue openen", note: "(Antwoorden zijn in het Engels voor nauwkeurigheid.)", searchAll: "🔎 Doorzoek alle GitHub-issues", searching: "GitHub doorzoeken...", ghFound: "Overeenkomende issues op GitHub:", ghNone: "Geen overeenkomende issues op GitHub.", ghError: "GitHub-zoeken is druk (limiet) — probeer zo opnieuw.", openDocs: "📖 Docs", copy: "Kopiëren", copied: "Gekopieerd!", prefill: "Vooraf ingevuld issue openen" },
    pl: { name: "Polski", title: "Asystent wsparcia", sub: "odpowiedzi z każdego wcześniejszego zgłoszenia", placeholder: "Opisz swój problem...", ask: "Zapytaj", intro: "Cześć! Odpowiadam ze wszystkich tematów wsparcia i mogę przeszukać wszystkie zgłoszenia GitHub na żywo. Pytaj o błędy instalacji, nieużywane GPU, Docker/NAS, tokeny API, modele i więcej.", common: "Częste tematy:", related: "Powiązane:", seeAlso: "Zobacz też:", noMatch: "Brak szybkiego dopasowania — przeszukuję GitHub...", openIssue: "Otwórz zgłoszenie na GitHub", note: "(Odpowiedzi są po angielsku dla dokładności.)", searchAll: "🔎 Przeszukaj wszystkie zgłoszenia GitHub", searching: "Przeszukiwanie GitHub...", ghFound: "Pasujące zgłoszenia na GitHub:", ghNone: "Brak pasujących zgłoszeń na GitHub.", ghError: "Wyszukiwarka GitHub zajęta (limit) — spróbuj za chwilę.", openDocs: "📖 Dokumentacja", copy: "Kopiuj", copied: "Skopiowano!", prefill: "Otwórz wstępnie wypełnione zgłoszenie" }
  };

  var LANG = (function () { try { return localStorage.getItem("sb-lang") || navigator.language.split("-")[0]; } catch (e) { return "en"; } })();
  if (!I18N[LANG]) LANG = "en";
  function t(k) { return (I18N[LANG] && I18N[LANG][k] != null) ? I18N[LANG][k] : I18N.en[k]; }

  var STOP = { the: 1, a: 1, an: 1, is: 1, are: 1, my: 1, i: 1, to: 1, of: 1, on: 1, in: 1, it: 1, and: 1, or: 1, for: 1, with: 1, how: 1, do: 1, does: 1, can: 1, why: 1, when: 1, me: 1, you: 1, not: 1, no: 1, get: 1, getting: 1 };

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
      .filter(function (r) { return r.s > 0; }).sort(function (a, b) { return b.s - a.s; }).map(function (r) { return { e: r.e, score: r.s }; });
  }

  // --- GitHub live search (public, CORS, no token) ---
  var ghCache = {};
  function searchGitHub(query, cb) {
    var key = query.toLowerCase();
    if (ghCache[key]) { cb(ghCache[key]); return; }
    var q = encodeURIComponent("repo:" + REPO + " is:issue " + query);
    fetch("https://api.github.com/search/issues?q=" + q + "&per_page=5&sort=updated", { headers: { Accept: "application/vnd.github+json" } })
      .then(function (r) { if (!r.ok) throw r.status; return r.json(); })
      .then(function (d) {
        var items = (d.items || []).map(function (it) { return { n: it.number, t: it.title, s: it.state, u: it.html_url }; });
        ghCache[key] = items; cb(items);
      })
      .catch(function () { cb(null); });
  }
  function issueCta() { return '<div class="sb-rel">Review a report with Issue draft.</div>' + sources; }
  function ghSearchChip() { return '<div class="sb-rel"><button class="sb-ghsearch" type="button">' + esc(t("searchAll")) + "</button></div>"; }

  function renderGh(items, query) {
    if (items === null) return '<div class="sb-note">' + esc(t("ghError")) + "</div>" + issueCta(query);
    if (!items.length) return '<div class="sb-note">' + esc(t("ghNone")) + "</div>" + issueCta(query);
    var html = "<strong>" + esc(t("ghFound")) + "</strong>";
    items.forEach(function (it) {
      var badge = '<span class="sb-badge sb-' + (it.s === "open" ? "op" : "cl") + '">' + esc(it.s) + "</span>";
      html += '<div class="sb-gh"><a href="' + esc(it.u) + '" target="_blank" rel="noopener">#' + it.n + " " + esc(it.t) + "</a> " + badge + "</div>";
    });
    return html + issueCta(query);
  }

  // ---- DOM ----
  var panel, msgs, input, langSel, head, lastQuery = "";

  // Discard legacy HTML transcripts. Keep only the current tab's DOM.
  try { localStorage.removeItem("sb-hist"); } catch (e) {}
  function addMsg(html, who) {
    var d = document.createElement("div");
    d.className = "sb-msg sb-" + who; d.innerHTML = html;
    msgs.appendChild(d); msgs.scrollTop = msgs.scrollHeight;
    return d;
  }

  function issueLinks(entry) {
    var bits = [];
    if (DOC_MAP[entry.id]) bits.push('<a href="' + DOC_MAP[entry.id] + '" target="_blank" rel="noopener">' + esc(t("openDocs")) + "</a>");
    if (entry.issues && entry.issues.length) {
      bits.push(t("related") + " " + entry.issues.map(function (n) {
        return '<a href="https://github.com/' + REPO + "/issues/" + n + '" target="_blank" rel="noopener">#' + n + "</a>";
      }).join(" "));
    }
    return bits.length ? '<div class="sb-rel">' + bits.join(" &nbsp;·&nbsp; ") + "</div>" : "";
  }
  function answerFor(entry, alsoSee) {
    var html = "<strong>" + esc(entry.title) + "</strong><br>" + md(entry.answer);
    var note = t("note"); if (note) html += '<div class="sb-note">' + esc(note) + "</div>";
    html += issueLinks(entry) || sources;
    if (alsoSee && alsoSee.length) {
      html += '<div class="sb-rel">' + t("seeAlso") + " " + alsoSee.map(function (e) {
        return '<button class="sb-chip" data-id="' + e.id + '">' + esc(e.title) + "</button>";
      }).join(" ") + "</div>";
    }
    return html + ghSearchChip();
  }
  function chips(list) {
    return '<div class="sb-chips">' + list.map(function (e) { return '<button class="sb-chip" data-id="' + e.id + '">' + esc(e.title) + "</button>"; }).join("") + "</div>";
  }

  async function doGitHub(query) {
    query = await tools.review(query, "search");
    if (!query) return;
    var typing = addMsg('<span class="sb-typing">' + esc(t("searching")) + "</span>", "bot", true);
    searchGitHub(query, function (items) { typing.innerHTML = renderGh(items, query); msgs.scrollTop = msgs.scrollHeight; });
  }
  // --- Claude Haiku fallback (only when HAIKU_ENDPOINT is configured) ---
  function haikuContext(query) {
    var out = currentFacts();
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
  async function askHaiku(query, cb) {
    query = await tools.review(query, "ai");
    if (!query) { cb(null, "local"); return; }
    fetch(HAIKU_ENDPOINT, { credentials: "omit", signal: AbortSignal.timeout(30000), method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ question: query, context: ("Reply in the user’s language (" + tools.language(query, LANG) + ").\n" + haikuContext(query)).slice(0, 5900) }) })
      .then(function (r) { if (!r.ok) throw r.status; return r.json(); })
      .then(function (d) { cb(d && d.answer ? String(d.answer) : null); })
      .catch(function () { cb(null); });
  }
  function offerAi(el, query, label) {
    var more = document.createElement("div"), b = document.createElement("button");
    more.className = "chat-more";
    b.type = "button"; b.className = "sb-ghsearch sb-ask";
    b.textContent = label || (tools.language(query, LANG) === "de" ? "KI fragen, Antwort auf Deutsch" : "Not it? Ask the AI");
    b.addEventListener("click", function () { b.remove(); doHaiku(query); });
    more.appendChild(b); el.appendChild(more);
  }
  function doHaiku(query) {
    var typing = addMsg('<span class="sb-typing">' + esc(t("aiThinking")) + "</span>", "bot", true);
    askHaiku(query, function (answer, reason) {
      if (answer) {
        typing.innerHTML = '<span class="sb-aibadge">' + esc(t("aiBadge")) + "</span> " + md(answer) + sources + ghSearchChip();
        msgs.scrollTop = msgs.scrollHeight;
      } else {
        typing.innerHTML = (reason === "local" ? "Your message stayed local." : esc(t("aiError"))) + sources + ghSearchChip();
        offerAi(typing, query, reason === "local" ? "Ask the AI after all" : "Try again");
        msgs.scrollTop = msgs.scrollHeight;
      }
    });
  }
  // Pasted /doctor, /status, /gpu-verify JSON or a log with known failure signatures: answer from
  // the paste itself (support-diagnose.js), then show the matching KB steps.
  function showDiagnosis(dx) {
    addMsg("<strong>Diagnosis</strong><br>" + md(dx.markdown) + sources, "bot");
    if (dx.entries.length) addMsg(answerFor(dx.entries[0], dx.entries.slice(1)), "bot");
  }
  async function respond(query, local) {
    if (local) {
      var report = window.SupportDiagnose && window.SupportDiagnose.analyze(query, KB, LATEST);
      if (report) showDiagnosis(report);
      else doHaiku(query);
      return;
    }
    var data = await (window.upscalerReleases || releasesReady);
    if (data) {
      LATEST = data.stable;
      ALPHA = data.alpha;
      if (window.upscalerReleaseInfo.versionQuestion(query)) {
        addMsg(window.upscalerReleaseInfo.answer(data), "bot");
        return;
      }
    } else if (/version|release|alpha|stable/i.test(query)) {
      addMsg('Could not verify the latest versions. <a href="status.html">Check project status</a>.', "bot");
      return;
    }
    var dx = window.SupportDiagnose && window.SupportDiagnose.analyze(query, KB, LATEST);
    if (dx) { showDiagnosis(dx); return; }
    var hits = search(query);
    // A single shared word is not an answer. Weak matches go to the AI, as on the homepage.
    if (hits.length && (hits[0].score >= 6 || !HAIKU_ENDPOINT)) {
      var el = addMsg(answerFor(hits[0].e, hits.slice(1, 3).map(function (h) { return h.e; })), "bot");
      if (HAIKU_ENDPOINT) offerAi(el, query);
      return;
    }
    if (HAIKU_ENDPOINT) { doHaiku(query); return; }
    addMsg(esc(t("noMatch")), "bot");
    addMsg(sources + ghSearchChip(), "bot");
  }
  function send() {
    var request = prepare(input.value), q = request.text; if (!q) return;
    lastQuery = q; addMsg(esc(q.length > 400 ? q.slice(0, 400) + "\u2026 (" + q.length + " characters pasted)" : q), "user"); input.value = "";
    setTimeout(function () { respond(q, request.local); }, 120);
  }

  function buildCSS() {
    var css = ""
      + ".sb-fab{position:fixed;right:20px;bottom:20px;z-index:9998;width:56px;height:56px;border-radius:50%;border:0;cursor:pointer;background:#3b82f6;color:#ffffff;font-size:24px;box-shadow:0 6px 20px rgba(0,0,0,.35)}"
      + ".sb-fab:hover{filter:brightness(1.08)}"
      + ".sb-panel{position:fixed;right:20px;bottom:88px;z-index:9999;width:380px;height:520px;max-width:calc(100vw - 32px);max-height:calc(100vh - 120px);min-width:300px;min-height:340px;display:none;flex-direction:column;background:#11141b;color:#e6e9ef;border:1px solid #1f2430;border-radius:14px;box-shadow:0 12px 40px rgba(0,0,0,.5);overflow:hidden;font:14px/1.5 system-ui,-apple-system,Segoe UI,Roboto,sans-serif}"
      + ".sb-panel.open{display:flex}"
      + ".sb-grip{position:absolute;top:0;left:0;width:20px;height:20px;cursor:nwse-resize;z-index:3;background:linear-gradient(135deg,#3b82f6 0,#3b82f6 38%,transparent 38%);border-top-left-radius:14px;opacity:.55}"
      + ".sb-grip:hover{opacity:1}"
      + ".sb-head{display:flex;align-items:center;gap:8px;padding:12px 14px 12px 22px;background:#161a23;border-bottom:1px solid #1f2430}"
      + ".sb-head-t{display:flex;flex-direction:column;min-width:0}"
      + ".sb-head b{font-size:14px}.sb-head .sb-sub{color:#8b93a7;font-size:11px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
      + ".sb-lang{margin-left:auto;background:#0c0f16;color:#c7cdd9;border:1px solid #2a3040;border-radius:6px;font-size:11px;padding:3px 4px;cursor:pointer}"
      + ".sb-x{background:0;border:0;color:#8b93a7;font-size:20px;cursor:pointer;line-height:1}"
      + ".sb-msgs{flex:1;overflow-y:auto;padding:14px;display:flex;flex-direction:column;gap:10px}"
      + ".sb-msg{padding:9px 12px;border-radius:10px;max-width:92%;word-wrap:break-word}"
      + ".sb-bot{background:#1f2430;align-self:flex-start;border-bottom-left-radius:3px}"
      + ".sb-user{background:#3b82f6;color:#ffffff;align-self:flex-end;border-bottom-right-radius:3px}"
      + ".sb-msg code{background:#0c0f16;padding:1px 5px;border-radius:4px;font-size:12px}"
      + ".sb-msg pre{position:relative;background:#0c0f16;padding:9px;border-radius:6px;overflow-x:auto;margin:6px 0}.sb-msg pre code{background:0;padding:0}"
      + ".sb-msg a{color:#3b82f6}"
      + ".sb-copy{position:absolute;top:6px;right:6px;background:#3b82f6;color:#ffffff;border:0;border-radius:5px;font-size:10px;padding:2px 7px;cursor:pointer;opacity:.85}.sb-copy:hover{opacity:1}"
      + ".sb-note{margin-top:6px;font-size:11px;color:#8b93a7;font-style:italic}"
      + ".sb-gh{margin:4px 0;font-size:13px}"
      + ".sb-badge{font-size:10px;padding:1px 7px;border-radius:999px;margin-left:4px;vertical-align:middle}"
      + ".sb-op{background:#16351f;color:#7ee2a8;border:1px solid #2f6b43}.sb-cl{background:#3a1f2b;color:#f0a0b8;border:1px solid #6b2f47}"
      + ".sb-typing{opacity:.7}"
      + ".sb-aibadge{display:inline-block;background:#3b82f6;color:#fff;font-size:10px;font-weight:600;padding:1px 7px;border-radius:999px;margin-right:6px;vertical-align:middle}"
      + ".sb-rel{margin-top:8px;font-size:12px;color:#8b93a7}.sb-rel a{margin-right:2px}"
      + ".sb-chips{display:flex;flex-wrap:wrap;gap:6px;margin-top:8px}"
      + ".sb-chip,.sb-ghsearch{background:#0c0f16;border:1px solid #2a3040;color:#c7cdd9;border-radius:999px;padding:5px 10px;font-size:12px;cursor:pointer;text-align:left}"
      + ".sb-chip:hover,.sb-ghsearch:hover{border-color:#3b82f6;color:#fff}"
      + ".sb-foot{display:flex;gap:8px;padding:10px;border-top:1px solid #1f2430;background:#161a23}"
      + ".sb-foot textarea{flex:1;background:#0c0f16;border:1px solid #2a3040;color:#e6e9ef;border-radius:8px;padding:9px 10px;font-size:14px}"
      + ".sb-foot textarea:focus{outline:0;border-color:#3b82f6}"
      + ".sb-foot .sb-send{background:#3b82f6;color:#ffffff;border:0;border-radius:8px;padding:0 14px;font-weight:600;cursor:pointer}";
    var st = document.createElement("style"); st.textContent = css; document.head.appendChild(st);
  }

  function applyLangChrome() {
    head.querySelector("b").textContent = t("title");
    head.querySelector(".sb-sub").textContent = t("sub");
    input.placeholder = t("placeholder");
    panel.querySelector(".sb-send").textContent = t("ask");
  }
  function enableResize(grip) {
    var sx, sy, sw, sh, active = false;
    function move(e) {
      if (!active) return;
      var w = Math.min(Math.max(sw + (sx - e.clientX), 300), window.innerWidth - 40);
      var h = Math.min(Math.max(sh + (sy - e.clientY), 340), window.innerHeight - 100);
      panel.style.width = w + "px"; panel.style.height = h + "px";
    }
    function up() { active = false; document.removeEventListener("pointermove", move); document.removeEventListener("pointerup", up); try { localStorage.setItem("sb-size", panel.style.width + "|" + panel.style.height); } catch (e) {} }
    grip.addEventListener("pointerdown", function (e) { active = true; sx = e.clientX; sy = e.clientY; sw = panel.offsetWidth; sh = panel.offsetHeight; document.addEventListener("pointermove", move); document.addEventListener("pointerup", up); e.preventDefault(); });
  }

  function build() {
    buildCSS();
    var fab = document.createElement("button");
    fab.className = "sb-fab"; fab.setAttribute("aria-label", "Open support assistant"); fab.innerHTML = "&#128172;";
    document.body.appendChild(fab);

    panel = document.createElement("div");
    panel.className = "sb-panel"; panel.setAttribute("role", "dialog"); panel.setAttribute("aria-label", "Support assistant");
    var opts = Object.keys(I18N).map(function (k) { return '<option value="' + k + '"' + (k === LANG ? " selected" : "") + ">" + esc(I18N[k].name) + "</option>"; }).join("");
    panel.innerHTML =
      '<div class="sb-grip" title="Drag to resize" aria-hidden="true"></div>'
      + '<div class="sb-head"><div class="sb-head-t"><b></b><span class="sb-sub"></span></div>'
      + '<select class="sb-lang" aria-label="Language">' + opts + "</select>"
      + '<button class="sb-x" aria-label="Close">&times;</button></div>'
      + '<div class="sb-msgs"></div>'
      + '<div class="sb-foot"><textarea rows="1" aria-label="Your question"></textarea><button type="button" class="sb-send"></button></div>';
    document.body.appendChild(panel);

    head = panel.querySelector(".sb-head");
    msgs = panel.querySelector(".sb-msgs");
    input = panel.querySelector(".sb-foot textarea");
    prepare = tools.attach(panel, input, panel.querySelector(".sb-foot"), function () { return navigator.language.indexOf(LANG) === 0 ? navigator.language : LANG; });
    langSel = panel.querySelector(".sb-lang");
    applyLangChrome();

    try { var saved = localStorage.getItem("sb-size"); if (saved) { var sp = saved.split("|"); if (sp[0]) panel.style.width = sp[0]; if (sp[1]) panel.style.height = sp[1]; } } catch (e) {}
    enableResize(panel.querySelector(".sb-grip"));

    var opened = false;
    function open() {
      panel.classList.add("open");
      if (!opened) {
        opened = true;
        releasesReady = loadReleases();
        if (KB) {
          addMsg(esc(t("intro")), "bot", true);
          var common = ["gpu-on-cpu", "install-checksum", "api-token", "nas-setup", "docker-unreachable", "choose-model"]
            .map(function (id) { return KB.entries.filter(function (e) { return e.id === id; })[0]; }).filter(Boolean);
          addMsg(esc(t("common")) + chips(common), "bot", true);
        } else { addMsg("Loading...", "bot", true); }
      }
      setTimeout(function () { input.focus(); }, 50);
    }
    function close() { panel.classList.remove("open"); }

    fab.addEventListener("click", function () { panel.classList.contains("open") ? close() : open(); });
    panel.querySelector(".sb-x").addEventListener("click", close);
    panel.querySelector(".sb-send").addEventListener("click", send);
    input.addEventListener("keydown", function (e) { if (e.key === "Enter" && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); } });
    langSel.addEventListener("change", function () { LANG = I18N[langSel.value] ? langSel.value : "en"; try { localStorage.setItem("sb-lang", LANG); } catch (e) {} applyLangChrome(); });

    // Delegated clicks: topic chips, GitHub-search button, code copy.
    panel.addEventListener("click", function (e) {
      var chip = e.target.closest && e.target.closest(".sb-chip");
      if (chip) {
        var entry = KB && KB.entries.filter(function (x) { return x.id === chip.getAttribute("data-id"); })[0];
        if (entry) { addMsg(esc(entry.title), "user"); setTimeout(function () { addMsg(answerFor(entry, []), "bot"); }, 100); }
        return;
      }
      if (e.target.closest && e.target.closest(".sb-ghsearch:not(.sb-ask)")) { if (lastQuery) doGitHub(lastQuery); return; }
      var cp = e.target.closest && e.target.closest(".sb-copy");
      if (cp) {
        var pre = cp.closest("pre"); var code = pre && pre.querySelector("code");
        var txt = code ? code.textContent : (pre ? pre.textContent : "");
        if (navigator.clipboard) navigator.clipboard.writeText(txt);
        cp.textContent = t("copied"); setTimeout(function () { cp.textContent = t("copy"); }, 1200);
      }
    });

    // Inject copy buttons into any code block (delegation handles the click).
    var mo = new MutationObserver(function () {
      msgs.querySelectorAll("pre:not([data-cp])").forEach(function (pre) {
        pre.setAttribute("data-cp", "1");
        var b = document.createElement("button"); b.className = "sb-copy"; b.type = "button"; b.textContent = t("copy");
        pre.appendChild(b);
      });
    });
    mo.observe(msgs, { childList: true, subtree: true });
  }

  function load() {
    // shared diagnostics (pasted /doctor JSON and logs); the bot works without it, just less precisely
    if (!window.SupportDiagnose) { var ds = document.createElement("script"); ds.src = "assets/support-diagnose.js?v=2"; document.head.appendChild(ds); }
    fetch("assets/support-kb.json", { cache: "no-cache" }).then(function (r) { return r.json(); }).then(function (d) { KB = d; }).catch(function () { KB = null; });
  }

  function start() {
    tools = window.ChatTools;
    build();
    load();
  }
  var css = document.createElement("link");
  css.rel = "stylesheet";
  css.href = "assets/chat-tools.css?v=2";
  document.head.appendChild(css);
  var helper = document.createElement("script");
  helper.src = "assets/chat-tools.js?v=2";
  helper.onload = start;
  document.head.appendChild(helper);
})();
