// AI Upscaler Plugin - Sidebar Integration v1.7.13
// Adds sidebar menu item and quick-access panel
(function() {
    'use strict';

    const PLUGIN_VERSION = '1.8.3.39';
    var _observer = null;
    var _observerAttached = false;

    // Text escaping helper for safe innerHTML (matches configurationpage.html esc())
    function esc(s) { if (!s) return ''; return String(s).replace(/[&<>"']/g, function(c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }

    // Add sidebar menu item for AI Upscaler Plugin
    function addSidebarItem() {
        var navDrawer = document.querySelector('.navDrawer-scrollContainer');
        if (!navDrawer || document.querySelector('#aiUpscalerSidebarItem')) {
            return;
        }

        // Create the sidebar item
        var sidebarItem = document.createElement('a');
        sidebarItem.id = 'aiUpscalerSidebarItem';
        sidebarItem.className = 'navMenuOption lnkMediaFolder';
        sidebarItem.href = '#';
        sidebarItem.setAttribute('data-itemid', 'aiupscaler');

        var iconSpan = document.createElement('span');
        iconSpan.className = 'navMenuOptionIcon material-icons';
        iconSpan.textContent = 'smart_display';
        sidebarItem.appendChild(iconSpan);

        var textSpan = document.createElement('span');
        textSpan.className = 'navMenuOptionText';
        textSpan.textContent = 'AI Upscaler';
        sidebarItem.appendChild(textSpan);

        // Find the right position (after Dashboard, before other plugins)
        var dashboardItem = navDrawer.querySelector('a[href="#/dashboard.html"]');
        var parentNode = dashboardItem ? dashboardItem.parentNode : navDrawer;

        if (dashboardItem && dashboardItem.nextSibling) {
            parentNode.insertBefore(sidebarItem, dashboardItem.nextSibling);
        } else {
            parentNode.appendChild(sidebarItem);
        }

        // Add click handler
        sidebarItem.addEventListener('click', function(e) {
            e.preventDefault();
            showUpscalerPanel();
        });

        console.log('AI Upscaler: Sidebar item added successfully');
    }

    // Show the AI Upscaler settings panel
    function showUpscalerPanel() {
        // Remove existing panel if present
        var existingPanel = document.querySelector('#aiUpscalerPanel');
        if (existingPanel) {
            existingPanel.remove();
        }

        // Create main panel
        var panel = document.createElement('div');
        panel.id = 'aiUpscalerPanel';
        panel.className = 'page libraryPage backdropPage pageWithAbsoluteTabs withTabs';
        panel.style.cssText = 'position:fixed;top:0;left:0;right:0;bottom:0;background:var(--theme-body-bg);z-index:1000;overflow-y:auto;';

        panel.innerHTML = '<div class="pageHeader">' +
            '<div class="pageHeaderContent">' +
            '<button type="button" class="headerBackButton" id="aiUpscalerBack">' +
            '<span class="material-icons">arrow_back</span>' +
            '</button>' +
            '<h1 class="pageTitle">AI Upscaler Plugin v' + esc(PLUGIN_VERSION) + '</h1>' +
            '</div></div>' +
            '<div class="pageContainer"><div class="content-primary">' +

            '<!-- System Status -->' +
            '<div class="verticalSection">' +
            '<h2 class="sectionTitle">System Status</h2>' +
            '<div class="cardBox visualCardBox" style="margin:1em 0;">' +
            '<div class="cardText" id="systemStatus">' +
            '<div>Status: <span id="pluginStatus" style="color:#00d4ff;">Loading...</span></div>' +
            '<div>Version: ' + esc(PLUGIN_VERSION) + '</div>' +
            '<div>Hardware: <span id="hardwareInfo">Detecting...</span></div>' +
            '<div>AI Service: <span id="serviceInfo">Checking...</span></div>' +
            '</div></div></div>' +

            '<!-- Quick Actions -->' +
            '<div class="verticalSection">' +
            '<h2 class="sectionTitle">Quick Actions</h2>' +
            '<div style="display:flex;gap:1em;flex-wrap:wrap;margin:1em 0;">' +
            '<button type="button" class="raised button-submit" id="runBenchmarkBtn"><span>Run Hardware Test</span></button>' +
            '<button type="button" class="raised button-submit" id="autoOptimizeBtn"><span>Auto-Optimize</span></button>' +
            '<button type="button" class="raised button-submit" id="clearCacheBtn"><span>Clear Cache</span></button>' +
            '<button type="button" class="raised button-submit" id="openSettingsBtn"><span>Open Settings</span></button>' +
            '</div></div>' +

            '<!-- Benchmark Console -->' +
            '<div class="verticalSection">' +
            '<h2 class="sectionTitle">Benchmark Console</h2>' +
            '<div class="cardBox visualCardBox" style="margin:1em 0;">' +
            '<div style="background:#1a1a1a;color:#00ff00;font-family:Courier New,monospace;padding:1em;border-radius:4px;height:300px;overflow-y:auto;font-size:12px;" id="benchmarkConsole">' +
            '</div>' +
            '<div style="margin-top:0.5em;">' +
            '<input type="text" class="emby-input" id="consoleCommandInput" placeholder="Enter command (benchmark, status, optimize, clear, help)" style="width:100%;">' +
            '</div></div></div>' +

            '<!-- Hardware Information -->' +
            '<div class="verticalSection">' +
            '<h2 class="sectionTitle">Hardware Information</h2>' +
            '<div class="cardBox visualCardBox" style="margin:1em 0;">' +
            '<div class="cardText" id="hardwareDetails">' +
            '<div><strong>CPU Cores:</strong> <span id="cpuInfo">Detecting...</span></div>' +
            '<div><strong>GPU:</strong> <span id="gpuInfo">Detecting...</span></div>' +
            '<div><strong>Platform:</strong> <span id="platformInfo">Detecting...</span></div>' +
            '<div><strong>Providers:</strong> <span id="providersInfo">Detecting...</span></div>' +
            '<div><strong>Recommended Model:</strong> <span id="recommendedModel">Analyzing...</span></div>' +
            '<div id="recommendedModelReason" style="font-size:11px;opacity:0.75;margin-top:2px;"></div>' +
            // v1.8.3.20 - the filter suggestion, mirroring the player's Auto tab. Hidden
            // until there IS a suggestion that differs from the current preset; applying
            // goes through the normal /filter-config save path, never automatically.
            '<div id="suggestedFilterRow" style="display:none;margin-top:6px;font-size:11px;">' +
              '<span id="suggestedFilterText" style="opacity:0.85;"></span> ' +
              '<button type="button" id="applySuggestedFilterBtn" class="raised" ' +
                'style="font-size:10px;padding:1px 7px;margin-left:4px;">Apply</button>' +
            '</div>' +
            '</div></div></div>' +

            '<!-- Cache & Jobs -->' +
            '<div class="verticalSection">' +
            '<h2 class="sectionTitle">Live Stats</h2>' +
            '<div style="display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:1em;margin:1em 0;">' +
            '<div class="cardBox visualCardBox"><div class="cardText">' +
            '<div><strong>Active Jobs</strong></div>' +
            '<div style="font-size:24px;color:#00d4ff;" id="activeJobs">--</div>' +
            '</div></div>' +
            '<div class="cardBox visualCardBox"><div class="cardText">' +
            '<div><strong>Service Status</strong></div>' +
            '<div style="font-size:24px;color:#00d4ff;" id="serviceStatus">--</div>' +
            '</div></div>' +
            '<div class="cardBox visualCardBox"><div class="cardText">' +
            '<div><strong>GPU Active</strong></div>' +
            '<div style="font-size:24px;color:#00d4ff;" id="gpuActive">--</div>' +
            '</div></div>' +
            '<div class="cardBox visualCardBox"><div class="cardText">' +
            '<div><strong>Cache Size</strong></div>' +
            '<div style="font-size:24px;color:#00d4ff;" id="cacheSize">--</div>' +
            '</div></div>' +
            '</div></div>' +

            '</div></div>';

        document.body.appendChild(panel);

        // Initialize console with safe DOM
        resetConsole();

        // Add event handlers
        setupPanelHandlers();
        loadSystemInfo();
        startLiveMonitoring();
    }

    // Reset console to initial state (safe DOM, no innerHTML)
    function resetConsole() {
        var consoleEl = document.getElementById('benchmarkConsole');
        if (!consoleEl) return;
        consoleEl.textContent = '';
        appendConsoleLine(consoleEl, 'AI Upscaler Plugin v' + PLUGIN_VERSION + ' - Benchmark Console');
        appendConsoleLine(consoleEl, 'Ready for hardware testing...');
        appendConsoleLine(consoleEl, "Type 'help' for available commands");
        appendConsolePrompt(consoleEl);
    }

    var MAX_CONSOLE_LINES = 200;

    function appendConsoleLine(consoleEl, text, color) {
        var div = document.createElement('div');
        div.textContent = text;
        if (color) div.style.color = color;
        consoleEl.appendChild(div);
        // Cap console lines to prevent unbounded DOM growth
        while (consoleEl.children.length > MAX_CONSOLE_LINES) {
            consoleEl.removeChild(consoleEl.firstChild);
        }
    }

    function appendConsolePrompt(consoleEl) {
        var div = document.createElement('div');
        div.style.marginTop = '1em';
        var prompt = document.createElement('span');
        prompt.style.color = '#ffff00';
        prompt.textContent = 'upscaler@jellyfin:~$ ';
        div.appendChild(prompt);
        var input = document.createElement('span');
        input.id = 'consoleInput';
        div.appendChild(input);
        consoleEl.appendChild(div);
    }

    // Setup event handlers for the panel
    function setupPanelHandlers() {
        // Back button
        document.getElementById('aiUpscalerBack').addEventListener('click', function() {
            stopLiveMonitoring();
            document.getElementById('aiUpscalerPanel').remove();
        });

        // Quick action buttons
        document.getElementById('runBenchmarkBtn').addEventListener('click', runBenchmark);
        document.getElementById('autoOptimizeBtn').addEventListener('click', autoOptimize);
        document.getElementById('clearCacheBtn').addEventListener('click', clearCache);
        document.getElementById('openSettingsBtn').addEventListener('click', openSettings);

        // Console input
        var consoleInput = document.getElementById('consoleCommandInput');
        consoleInput.addEventListener('keypress', function(e) {
            if (e.key === 'Enter') {
                executeConsoleCommand(this.value);
                this.value = '';
            }
        });
    }

    // Console command execution
    function executeConsoleCommand(command) {
        var consoleEl = document.getElementById('benchmarkConsole');
        var cmd = command.toLowerCase().trim();

        // Add command to console (safe DOM)
        var commandLine = document.createElement('div');
        var prompt = document.createElement('span');
        prompt.style.color = '#ffff00';
        prompt.textContent = 'upscaler@jellyfin:~$ ';
        commandLine.appendChild(prompt);
        commandLine.appendChild(document.createTextNode(command));
        consoleEl.appendChild(commandLine);

        switch(cmd) {
            case 'benchmark':
                appendConsoleLine(consoleEl, 'Starting hardware benchmark...');
                runBenchmark();
                break;
            case 'status':
                appendConsoleLine(consoleEl, 'Fetching status...');
                if (!window.ApiClient) { appendConsoleLine(consoleEl, 'Error: ApiClient not available', '#ff0000'); break; }
                ApiClient.getJSON(ApiClient.getUrl('Upscaler/status')).then(function(data) {
                    appendConsoleLine(consoleEl, 'Plugin Status: ' + (data.status || 'Active'));
                    appendConsoleLine(consoleEl, 'Version: ' + PLUGIN_VERSION);
                    appendConsoleLine(consoleEl, 'Processing: ' + (data.isProcessing ? 'Yes' : 'No'));
                    consoleEl.scrollTop = consoleEl.scrollHeight;
                });
                break;
            case 'optimize':
                appendConsoleLine(consoleEl, 'Running auto-optimization...');
                autoOptimize();
                break;
            case 'clear':
                resetConsole();
                return;
            case 'help':
                appendConsoleLine(consoleEl, 'Available commands:');
                appendConsoleLine(consoleEl, '- benchmark: Run hardware test');
                appendConsoleLine(consoleEl, '- status: Show plugin status');
                appendConsoleLine(consoleEl, '- optimize: Auto-optimize settings');
                appendConsoleLine(consoleEl, '- clear: Clear console');
                appendConsoleLine(consoleEl, '- help: Show this help');
                break;
            default:
                appendConsoleLine(consoleEl, "Unknown command: " + command + ". Type 'help' for available commands");
        }

        // Auto-scroll to bottom
        consoleEl.scrollTop = consoleEl.scrollHeight;
    }

    // Load system information from real API endpoints
    // Note: API calls rely on browser/fetch default timeouts; no explicit timeout is set.
    function gpuStatus(hw) {
        if ((hw.ServiceAvailable ?? hw.serviceAvailable) === false) return 'Service unavailable';
        var active = hw.UsingGpu ?? hw.usingGpu;
        return active == null ? 'Unknown' : active ? 'GPU active' : 'CPU mode';
    }

    function loadSystemInfo() {
        if (!window.ApiClient) {
            console.warn('AI Upscaler: ApiClient not available yet');
            return;
        }

        // Fetch hardware info
        ApiClient.getJSON(ApiClient.getUrl('Upscaler/hardware-benchmark')).then(function(data) {
            if (data && data.success) {
                var statusEl = document.getElementById('pluginStatus');
                if (statusEl) { statusEl.textContent = 'Active'; statusEl.style.color = '#00c853'; }

                var hw = data.hardware;
                if (hw) {
                    var cpuEl = document.getElementById('cpuInfo');
                    if (cpuEl) cpuEl.textContent = (hw.CpuCores ?? hw.cpuCores ?? '?') + ' Cores';
                    var gpuEl = document.getElementById('gpuInfo');
                    var summary = document.getElementById('hardwareInfo');
                    if (gpuEl) gpuEl.textContent = gpuStatus(hw);
                    if (summary) summary.textContent = gpuStatus(hw);
                    var platEl = document.getElementById('platformInfo');
                    var system = data.system || {};
                    if (platEl) platEl.textContent = system.Platform || system.platform || 'Unknown';
                    var provEl = document.getElementById('providersInfo');
                    if (provEl) provEl.textContent = (hw.AvailableProviders || hw.availableProviders || []).join(', ') || '-';
                }

                var rec = data.recommendations;
                if (rec) {
                    var recEl = document.getElementById('recommendedModel');
                    if (recEl) recEl.textContent = rec.RecommendedModel || rec.recommendedModel || '-';
                    // v1.8.3.13 - say WHY, not just what
                    var reasonEl = document.getElementById('recommendedModelReason');
                    if (reasonEl) reasonEl.textContent = rec.Reason || rec.reason || rec.recommendationReason || '';
                }
                loadFilterSuggestion();
            }
        }).catch(function(error) {
            console.error('Failed to load system info:', error);
            var statusEl = document.getElementById('pluginStatus');
            if (statusEl) { statusEl.textContent = 'Error'; statusEl.style.color = '#ff5252'; }
        });

        // v1.8.3.20 - the filter suggestion. Auto never applies a look on its own any
        // more (that silently decided your taste on first playback); it offers one here
        // and in the player, and only when its opinion differs from what you have set.
        function loadFilterSuggestion() {
            var row = document.getElementById('suggestedFilterRow');
            if (!row) return;
            Promise.all([
                ApiClient.getJSON(ApiClient.getUrl('Upscaler/recommend-model') + '?isBatch=true'),
                ApiClient.getPluginConfiguration('f87f700e-679d-43e6-9c7c-b3a410dc3f22')
            ]).then(function(res) {
                var pick = res[0] || {}, cfg = res[1] || {};
                var suggested = pick.recommended_filter || '';
                var current = (cfg.ActiveFilterPreset || '').toLowerCase();
                var autoOn = cfg.EnableAutoModelSelection !== false;
                if (!autoOn || !suggested || suggested === 'none' || suggested.toLowerCase() === current) {
                    row.style.display = 'none';
                    return;
                }
                var txt = document.getElementById('suggestedFilterText');
                if (txt) {
                    txt.textContent = 'Suggested look' + (pick.filter_reason ? ' (' + pick.filter_reason + ')' : '') +
                        ': ' + suggested;
                }
                var btn = document.getElementById('applySuggestedFilterBtn');
                if (btn && !btn._wired) {
                    btn._wired = true;
                    btn.addEventListener('click', function() {
                        btn.disabled = true;
                        ApiClient.ajax({
                            type: 'POST',
                            url: ApiClient.getUrl('Upscaler/filter-config'),
                            // v1.8.3.22 - see player-integration.js: the DTO is { Enabled, Preset }.
                            data: JSON.stringify({ Preset: suggested, Enabled: true }),
                            contentType: 'application/json',
                            dataType: 'json'
                        }).then(function() {
                            showToast('Filter preset set to ' + suggested);
                            row.style.display = 'none';
                        }).catch(function() {
                            btn.disabled = false;
                            showToast('Could not set the preset');
                        });
                    });
                }
                row.style.display = '';
            }).catch(function() { row.style.display = 'none'; });
        }

        // Check AI service health via backend proxy
        ApiClient.getJSON(ApiClient.getUrl('Upscaler/service-health')).then(function(data) {
            var svcEl = document.getElementById('serviceInfo');
            if (svcEl) {
                if (data && data.success && data.available) {
                    svcEl.textContent = 'Connected';
                    svcEl.style.color = '#00c853';
                } else {
                    svcEl.textContent = 'Unavailable';
                    svcEl.style.color = '#ff5252';
                }
            }
        }).catch(function() {
            var svcEl = document.getElementById('serviceInfo');
            if (svcEl) { svcEl.textContent = 'Unreachable'; svcEl.style.color = '#ff5252'; }
        });
    }

    // Live monitoring interval
    var _monitorInterval = null;

    function startLiveMonitoring() {
        updateLiveStats();
        _monitorInterval = setInterval(updateLiveStats, 10000);
    }

    function stopLiveMonitoring() {
        if (_monitorInterval) {
            clearInterval(_monitorInterval);
            _monitorInterval = null;
        }
    }

    function updateLiveStats() {
        if (!window.ApiClient) return;

        // Jobs
        ApiClient.getJSON(ApiClient.getUrl('Upscaler/jobs')).then(function(data) {
            if (data && data.jobs) {
                var active = data.jobs.filter(function(j) { return j.status === 'Processing'; }).length;
                var el = document.getElementById('activeJobs');
                if (el) el.textContent = active;
            }
        }).catch(function() {});

        // Cache stats
        ApiClient.getJSON(ApiClient.getUrl('Upscaler/cache/stats')).then(function(data) {
            if (data) {
                var el = document.getElementById('cacheSize');
                if (el) {
                    var mb = ((data.TotalSize ?? data.totalSize ?? 0) / 1024 / 1024).toFixed(1);
                    el.textContent = mb + ' MB';
                }
            }
        }).catch(function() {});

        // Fallback status (service + GPU)
        ApiClient.getJSON(ApiClient.getUrl('Upscaler/fallback')).then(function(data) {
            if (data) {
                var svcEl = document.getElementById('serviceStatus');
                if (svcEl) {
                    svcEl.textContent = data.serviceAvailable ? 'Online' : 'Offline';
                    svcEl.style.color = data.serviceAvailable ? '#00c853' : '#ff5252';
                }
                var gpuEl = document.getElementById('gpuActive');
                if (gpuEl) {
                    gpuEl.textContent = data.serviceAvailable ? gpuStatus(data) : 'Offline';
                    gpuEl.style.color = data.usingGpu ? '#00c853' : '#ffab00';
                }
            }
        }).catch(function() {});
    }

    // Quick action functions
    function runBenchmark() {
        if (!window.ApiClient) return;
        var consoleEl = document.getElementById('benchmarkConsole');

        if (consoleEl) appendConsoleLine(consoleEl, 'Starting hardware benchmark via API...');

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('Upscaler/benchmark'),
            contentType: 'application/json'
        }).then(function(data) {
            if (data && data.success) {
                if (data.serviceAvailable === false) {
                    if (consoleEl) appendConsoleLine(consoleEl, data.message || 'Service unavailable', '#ffab00');
                    return;
                }
                var result = data.results || {};
                var hw = result.hardware || {};
                var rec = result.optimalSettings || {};
                var sys = result.systemInfo || {};
                if (consoleEl) {
                    appendConsoleLine(consoleEl, '');
                    appendConsoleLine(consoleEl, 'Benchmark Results:', '#00ff00');
                    appendConsoleLine(consoleEl, '- Platform: ' + String(sys.Platform || sys.platform || 'Unknown'), '#00ff00');
                    appendConsoleLine(consoleEl, '- CPU Cores: ' + String(hw.CpuCores || hw.cpuCores || sys.ProcessorCount || '?'), '#00ff00');
                    appendConsoleLine(consoleEl, '- GPU: ' + gpuStatus(hw), '#00ff00');
                    appendConsoleLine(consoleEl, '- Recommended Model: ' + String(rec.RecommendedModel || rec.recommendedModel || '-'), '#00ff00');
                    appendConsoleLine(consoleEl, '- Recommended Quality: ' + String(rec.RecommendedQuality || rec.recommendedQuality || '-'), '#00ff00');
                }
            } else {
                if (consoleEl) appendConsoleLine(consoleEl, 'Benchmark returned no data', '#ff0000');
            }
            if (consoleEl) consoleEl.scrollTop = consoleEl.scrollHeight;
        }).catch(function(error) {
            if (consoleEl) appendConsoleLine(consoleEl, 'API Error: ' + error, '#ff0000');
            if (consoleEl) consoleEl.scrollTop = consoleEl.scrollHeight;
        });
    }

    function autoOptimize() {
        if (!window.ApiClient) { showToast('ApiClient not available'); return; }
        // Call recommendations endpoint, then apply optimal settings
        ApiClient.getJSON(ApiClient.getUrl('Upscaler/hardware-benchmark')).then(function(data) {
            if (data && data.success && data.recommendations && (data.recommendations.RecommendedModel || data.recommendations.recommendedModel)) {
                var rec = data.recommendations;
                // Update plugin config with recommended settings
                return ApiClient.getPluginConfiguration('f87f700e-679d-43e6-9c7c-b3a410dc3f22').then(function(config) {
                    config.Model = rec.RecommendedModel || rec.recommendedModel || config.Model;
                    config.QualityLevel = rec.RecommendedQuality || rec.recommendedQuality || config.QualityLevel;
                    config.MaxConcurrentStreams = rec.MaxConcurrentStreams || rec.maxConcurrentStreams || config.MaxConcurrentStreams;
                    config.HardwareAcceleration = rec.HardwareAcceleration ?? rec.hardwareAcceleration ?? config.HardwareAcceleration;
                    return ApiClient.updatePluginConfiguration('f87f700e-679d-43e6-9c7c-b3a410dc3f22', config).then(function() {
                        showToast('Settings auto-optimized: ' + String(rec.RecommendedModel || rec.recommendedModel || 'default') + ' / ' + String(rec.RecommendedQuality || rec.recommendedQuality || '-'));
                    });
                });
            } else {
                showToast('Could not fetch recommendations');
            }
        }).catch(function() {
            showToast('Auto-optimize failed - check AI service connection');
        });
    }

    function clearCache() {
        if (!window.ApiClient) { showToast('ApiClient not available'); return; }
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('Upscaler/cache/clear'),
            contentType: 'application/json'
        }).then(function() {
            showToast('Cache cleared successfully');
            updateLiveStats();
        }).catch(function() {
            showToast('Failed to clear cache');
        });
    }

    function openSettings() {
        // Navigate to plugin config page within Jellyfin SPA
        window.location.hash = '/configurationpage?name=' + encodeURIComponent('AI Upscaler Plugin');
        var panel = document.getElementById('aiUpscalerPanel');
        if (panel) {
            stopLiveMonitoring();
            panel.remove();
        }
    }

    function showToast(message) {
        if (typeof require !== 'undefined') {
            require(['toast'], function(toast) {
                toast(message);
            });
        }
    }

    // Initialize when DOM is ready
    function init() {
        // Wait for Jellyfin UI to load
        if (typeof require === 'undefined' || !document.querySelector('.navDrawer-scrollContainer')) {
            setTimeout(init, 1000);
            return;
        }

        addSidebarItem();

        // Re-add item when navigation changes (with guard against duplicate observers)
        if (!_observerAttached) {
            _observer = new MutationObserver(function(mutations) {
                mutations.forEach(function(mutation) {
                    if (mutation.type === 'childList' && !document.querySelector('#aiUpscalerSidebarItem')) {
                        setTimeout(addSidebarItem, 500);
                    }
                });
            });

            var navDrawer = document.querySelector('.navDrawer-scrollContainer');
            if (navDrawer) {
                _observer.observe(navDrawer, { childList: true, subtree: true });
                _observerAttached = true;
            }
        }
    }

    // Cleanup function to release all resources
    function cleanup() {
        stopLiveMonitoring();
        if (_observer) {
            _observer.disconnect();
            _observer = null;
            _observerAttached = false;
        }
        var panel = document.getElementById('aiUpscalerPanel');
        if (panel) panel.remove();
    }

    // Expose cleanup for external use (e.g., plugin unload)
    window._aiUpscalerSidebarCleanup = cleanup;

    // Start initialization
    init();

    console.log('AI Upscaler Plugin: Sidebar integration v' + PLUGIN_VERSION + ' loaded');
})();
