'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

// Exercise the real AMD module's renderers without creating an Emby session.
// Test-only exports are added in memory; the shipped settings module is unchanged.
const source = fs.readFileSync(path.join(__dirname, '../Emby.Xtream.Plugin/Configuration/Web/config.js'), 'utf8').replace(/\r\n/g, '\n');
assert.ok(source.includes('    return View;\n});'), 'module export seam changed');
const instrumented = source.replace('    return View;\n});',
    '    return { getSyncProgressDisplay, renderProgressBar, renderSyncResult, renderDashboardHistory, updateLiveRoutingControls, getLiveCategoryMode, captureLiveRefreshSettings, liveRefreshSettingsChanged, applyLiveCategoryFilters, getSelectedCategoryIds, updateLiveCategoryEditor, orphanThresholdPercent, readOrphanThreshold, updateOrphanCleanupControls, getDailySchedulePreview, buildTriggersForTask, connectionTestPayload, initializeDocumentaryPanels, resolveVodCategoryMode, withRememberedCategories, renderFolderCardCategories, refreshLibraryCategories, renderPendingOrphanGroups, loadPendingOrphans, commitPendingOrphans, updateLibrarySourcePanels, libraryPathHint };\n});');
const htmlEscape = text => String(text).replace(/&/g, '&amp;').replace(/</g, '&lt;')
    .replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
let renderers;
const api = { getUrl: (route, params) => ({ route, params }) };
const browser = {};
vm.runInNewContext(instrumented, {
    define: (_deps, factory) => { renderers = factory(function BaseView() {}, {}); },
    ApiClient: api, window: browser,
    document: {
        createTextNode: text => ({ text: String(text) }),
        createElement: () => ({
            text: '',
            appendChild(node) { this.text += node.text; },
            get innerHTML() { return htmlEscape(this.text); }
        })
    }
});

function historyHtml(entry) {
    const container = { innerHTML: '' };
    renderers.renderDashboardHistory({
        querySelector: selector => selector === '.dashboardHistoryContent' ? container : null
    }, { History: [Object.assign({
        StartTime: '2026-11-09T17:11:02Z', EndTime: '2026-11-09T17:18:09Z',
        WasMovieSync: true, MoviesTotal: 0, MoviesFailed: 0
    }, entry)] });
    return container.innerHTML;
}

const tests = [
    ['library path hints preserve Windows drives, network shares, and absolute destinations', () => {
        const hint = renderers.libraryPathHint;
        assert.equal(hint('D:\\', 'TV Shows'), 'D:\\TV Shows');
        assert.equal(hint('D:\\Media', 'Movies'), 'D:\\Media\\Movies');
        assert.equal(hint('\\\\nas\\emby', 'Movies'), '\\\\nas\\emby\\Movies');
        assert.equal(hint('D:\\Media', 'E:\\Documentaries'), 'E:\\Documentaries');
        assert.equal(hint('/media/xtream/', 'Movies'), '/media/xtream/Movies');
        assert.equal(hint('/', 'Movies'), '/Movies');
        assert.ok(!source.includes('/config/xtream'), 'the UI must not overwrite the server-selected default');
    }],
    ['VOD modes migrate safely, and missing categories round-trip through a refresh', () => {
        assert.equal(renderers.resolveVodCategoryMode(undefined, []), 'all');
        assert.equal(renderers.resolveVodCategoryMode(undefined, [4]), 'selected');
        assert.equal(renderers.resolveVodCategoryMode('selected', []), 'selected');
        const categories = renderers.withRememberedCategories([
            { CategoryId: '4', CategoryName: 'Sports' }, { CategoryId: 4, CategoryName: 'duplicate' }
        ], [4, 12, 12]);
        assert.equal(categories.length, 2);
        assert.equal(categories[0].CategoryName, 'Sports');
        assert.equal(categories[1].CategoryName, 'Currently unavailable (ID 12)');
        const card = {};
        renderers.renderFolderCardCategories(card, [{ CategoryId: 4, CategoryName: 'Sports' }], '4,12');
        assert.match(card.innerHTML, /data-category-id="12" checked/);
    }],
    ['category refresh uses GET only, dedupes concurrent clicks, and keeps choices on empty results', async () => {
        let calls = 0;
        let reply;
        api.getJSON = url => {
            calls++;
            assert.equal(url.route, 'XC2EMBY/Categories/Vod');
            assert.equal(url.params.FetchOnly, true);
            return new Promise(resolve => { reply = resolve; });
        };
        api.ajax = () => { throw new Error('category refresh must not write'); };
        api.updatePluginConfiguration = api.ajax;
        const status = {};
        const refresh = {};
        const instance = {
            view: { querySelectorAll: selector => selector.includes('Status') ? [status] : [refresh] },
            selectedVodCategoryIds: [4, 12],
        };
        const pending = renderers.refreshLibraryCategories(instance, 'Vod');
        assert.equal(renderers.refreshLibraryCategories(instance, 'Vod'), pending);
        assert.equal(calls, 1);
        assert.equal(refresh.disabled, true);
        reply([]);
        await pending;
        assert.equal(refresh.disabled, false);
        assert.match(status.textContent, /Selections were kept/);
        assert.deepEqual(instance.selectedVodCategoryIds, [4, 12]);
    }],
    ['documentary templates retain the shared sections and independent output controls', () => {
        const html = fs.readFileSync(path.join(__dirname, '../Emby.Xtream.Plugin/Configuration/Web/config.html'), 'utf8');
        const panel = name => html.split('class="tabPanel tab' + name + '" style="display:none;">')[1].split('<!-- end tab' + name + ' -->')[0];
        const panels = {
            '.tabMovies': { innerHTML: panel('Movies') }, '.tabSeries': { innerHTML: panel('Series') },
            '.tabDocumentaries': { innerHTML: '' }, '.tabDocuSeries': { innerHTML: '' },
        };
        renderers.initializeDocumentaryPanels({ querySelector: s => panels[s] });
        for (const p of Object.values(panels)) {
            assert.match(p.innerHTML, /Source Categories[\s\S]*Output Folders[\s\S]*>Sync<[\s\S]*Maintenance[\s\S]*Review Generated STRM Files/);
        }
        assert.match(panels['.tabDocumentaries'].innerHTML, /selDocumentarySourceMode[\s\S]*documentaryFoldersList/);
        assert.match(panels['.tabDocuSeries'].innerHTML, /docuSeriesSingleContainer[\s\S]*docuSeriesFoldersList/);
    }],
    ['genre routing hides only independent documentary selection and shows inherited scope', () => {
        const modes = {};
        const containers = {};
        const summaries = {};
        const warnings = {};
        const nodes = { '.chkEnableGenreBasedLibraryRouting': { checked: true },
            '.selMovieSourceMode': { value: 'all' }, '.selDocumentarySourceMode': { value: 'selected' } };
        for (const [folder, panel] of [['movie','Movies'], ['documentary','Documentaries'], ['series','Series'], ['docuSeries','DocuSeries']]) {
            const name = folder[0].toUpperCase() + folder.slice(1);
            const categoryRows = { style: {} };
            modes[folder] = nodes['.sel' + name + 'FolderMode'] = { value: folder === 'documentary' ? 'custom' : 'single' };
            containers[folder] = nodes['.' + folder + 'SingleContainer'] = { style: {}, querySelector: () => categoryRows };
            summaries[folder] = {};
            warnings[folder] = {};
            nodes['.tab' + panel] = { querySelector: s => s === '.librarySourceSummary' ? summaries[folder] : warnings[folder] };
        }
        const cards = ['Nature', 'History'].map(name => ({
            querySelector: () => ({ value: name }), querySelectorAll: () => [], getAttribute: () => '6',
        }));
        const view = {
            querySelector: s => nodes[s],
            querySelectorAll: s => s === '.documentaryFoldersList .folderCard' ? cards :
                s === '.seriesCategoryCheckbox:checked' ? [{}, {}] : [],
        };
        renderers.updateLibrarySourcePanels(view);
        assert.match(summaries.documentary.textContent, /Inherited from Movies: All provider categories.*assignments below still apply/);
        assert.match(summaries.docuSeries.textContent, /Inherited from TV Shows: 2 selected categories/);
        assert.match(warnings.documentary.textContent, /1 category maps.*last assignment wins/);
        assert.equal(containers.documentary.style.display, 'none');
        assert.equal(containers.docuSeries.style.display, 'none');
        nodes['.chkEnableGenreBasedLibraryRouting'].checked = false;
        modes.documentary.value = 'single';
        renderers.updateLibrarySourcePanels(view);
        assert.equal(containers.documentary.style.display, '');
        assert.match(summaries.documentary.textContent, /No source categories selected\. Sync is skipped/);
    }],
    ['orphan review escapes group labels and paths and posts only after confirmation', async () => {
        const nodes = {
            '.dashboardPendingOrphansCard': { style: {} }, '.btnCommitOrphans': {}, '.btnDismissOrphans': {},
            '.dashboardPendingOrphansContent': {}, '.pendingOrphansResult': {},
        };
        const view = { querySelector: s => nodes[s] };
        api.getJSON = () => Promise.resolve({
            Count: 2, ReviewToken: 'reviewed-batch',
            Groups: [{ Library: 'Movies', Paths: ['<markup>.strm'] }, { Library: 'TV & Docs', Paths: ['Episode.strm'] }],
        });
        await renderers.loadPendingOrphans(view);
        const html = nodes['.dashboardPendingOrphansContent'].innerHTML;
        assert.match(html, /Movies \(1\)[\s\S]*&lt;markup&gt;\.strm/);
        assert.match(html, /TV &amp; Docs \(1\)/);
        let confirmation;
        let request;
        api.ajax = options => { request = options; return new Promise(() => {}); };
        browser.confirm = prompt => { confirmation = prompt; return false; };
        renderers.commitPendingOrphans(view);
        assert.match(confirmation, /Delete up to 2 staged XC2EMBY STRM files/);
        assert.equal(request, undefined);
        browser.confirm = () => true;
        renderers.commitPendingOrphans(view);
        assert.equal(request.type, 'POST');
        assert.deepEqual(JSON.parse(request.data), { ReviewToken: 'reviewed-batch' });
        assert.equal(nodes['.btnCommitOrphans'].disabled, true);
    }],
    ['sync result preserves a reported zero completed count', () => {
        const element = { innerHTML: '' };
        renderers.renderSyncResult(element, { Success: false, Message: 'Canceled', Completed: 0, Total: 20 });
        assert.match(element.innerHTML, /0 \/ 20/);
        assert.match(element.innerHTML, /width:0%/);
    }],
    ['orphan threshold shows and saves zero, and invalid input does not disable the cap', () => {
        const { orphanThresholdPercent: display, readOrphanThreshold: save } = renderers;
        assert.equal(display(0), 0);
        assert.equal(save('0', 0), 0);
        assert.equal(save('0', 0.2), 0);
        assert.equal(display(0.205), 20.5);
        assert.equal(save('20.5', 0.205), 0.205);
        assert.equal(display(undefined), 20);
        assert.equal(save('85', 0), 0.85);
        assert.equal(save('', 0.2), 0.2);
        assert.equal(save('bad', undefined), 0.2);
        assert.equal(save('101', 0.5), 0.5);
    }],
    ['orphan cleanup summary distinguishes preview, automatic cleanup, and disabled cap', () => {
        const nodes = {
            '.chkCleanupOrphans': { checked: true }, '.chkEnableOrphanPreview': { checked: true },
            '.txtOrphanSafetyThreshold': { value: '20' }, '.orphanCleanupSummary': {}
        };
        const dependentRow = { style: {} };
        const view = { querySelector: s => nodes[s], querySelectorAll: () => [dependentRow] };
        renderers.updateOrphanCleanupControls(view);
        assert.match(nodes['.orphanCleanupSummary'].textContent, /Preview before deleting.*above 20%/);
        nodes['.chkEnableOrphanPreview'].checked = false;
        nodes['.txtOrphanSafetyThreshold'].value = '0';
        renderers.updateOrphanCleanupControls(view);
        assert.match(nodes['.orphanCleanupSummary'].textContent, /Automatic orphan cleanup.*cap disabled/);
        nodes['.chkCleanupOrphans'].checked = false;
        renderers.updateOrphanCleanupControls(view);
        assert.equal(dependentRow.style.display, 'none');
        assert.equal(nodes['.orphanCleanupSummary'].textContent, 'Orphan cleanup is off.');
        assert.equal(nodes['.txtOrphanSafetyThreshold'].value, '0');
    }],
    ['daily preview reflects enabled libraries, offsets, and midnight rollover', () => {
        const config = {
            AutoSyncEnabled: true, AutoSyncMode: 'daily', AutoSyncDailyTime: '23:45',
            SyncMovies: true, SyncDocumentaries: false, SyncSeries: true, SyncDocuSeries: true
        };
        const preview = () => Array.from(renderers.getDailySchedulePreview(config));
        assert.deepEqual(preview(), ['Movies 23:45', 'TV Shows 00:45', 'Docu Series 01:15']);
        assert.equal(renderers.buildTriggersForTask(config, 60)[0].TimeOfDayTicks, 45 * 600000000);
        config.SyncDocumentaries = true;
        assert.deepEqual(preview(), ['Movies 23:45', 'Documentaries 00:15', 'TV Shows 00:45', 'Docu Series 01:15']);
        config.AutoSyncEnabled = false;
        assert.deepEqual(preview(), []);
        config.AutoSyncEnabled = true;
        config.AutoSyncMode = 'interval';
        assert.deepEqual(preview(), []);
    }],
    ['provider connection test includes the unsaved form User-Agent, including explicit blank', () => {
        const values = { '.txtBaseUrl': ' https://provider.invalid/ ', '.txtUsername': 'demo',
            '.txtPassword': ' demo-password ', '.txtHttpUserAgent': ' VLC/3.0.21 ' };
        const payload = () => renderers.connectionTestPayload({ querySelector: selector => ({ value: values[selector] }) });
        assert.equal(payload().BaseUrl, 'https://provider.invalid');
        assert.equal(payload().Password, ' demo-password ');
        assert.equal(payload().HttpUserAgent, 'VLC/3.0.21');
        values['.txtHttpUserAgent'] = '';
        assert.equal(payload().HttpUserAgent, '');
    }],
    ['main settings separate cleanup, advanced sync, and connection troubleshooting', () => {
        const markup = fs.readFileSync(path.join(__dirname, '../Emby.Xtream.Plugin/Configuration/Web/config.html'), 'utf8');
        const settings = markup.slice(markup.indexOf('<!-- ===== Settings ===== -->'), markup.indexOf('<!-- end tabGeneric -->'));
        assert.match(settings, /Test Connection[\s\S]*?<summary>Connection Troubleshooting<\/summary>[\s\S]*?txtHttpUserAgent/);
        assert.match(settings, /File Cleanup[\s\S]*?Preview Orphans Before Deleting[\s\S]*?0 disables the percentage cap[\s\S]*?Prefer Local Copies/);
        assert.match(settings, /<summary>Advanced Sync Performance<\/summary>[\s\S]*?Reuse Cached Metadata &amp; Skip Unchanged Series[\s\S]*?Prefer Complete VOD Catalog[\s\S]*?<\/details>/);
        assert.match(settings, /Advanced Metadata[\s\S]*?old paths may become eligible for orphan cleanup/);
    }],
    ['shared relay controls show effective behavior without erasing advanced preferences', () => {
        const nodes = {
            '.chkSharedLiveTvRelay': { checked: true }, '.selOutputFormat': { value: 'ts' },
            '.chkLiveTvDirectPlay': { checked: true }, '.chkAdaptiveHlsFallback': { checked: true },
            '.txtAdaptiveHlsOverrideMinutes': {}, '.liveRoutingSummary': {}
        };
        const view = { querySelector: selector => nodes[selector] };
        renderers.updateLiveRoutingControls(view);
        assert.equal(nodes['.chkLiveTvDirectPlay'].disabled, true);
        assert.equal(nodes['.chkAdaptiveHlsFallback'].disabled, true);
        assert.equal(nodes['.txtAdaptiveHlsOverrideMinutes'].disabled, true);
        assert.equal(nodes['.chkAdaptiveHlsFallback'].checked, true);
        assert.match(nodes['.liveRoutingSummary'].textContent, /same-channel viewers share one provider connection/);
        nodes['.selOutputFormat'].value = 'm3u8';
        renderers.updateLiveRoutingControls(view);
        assert.equal(nodes['.chkLiveTvDirectPlay'].disabled, false);
        assert.equal(nodes['.chkAdaptiveHlsFallback'].disabled, true);
        assert.equal(nodes['.chkSharedLiveTvRelay'].disabled, true);
        assert.equal(nodes['.chkSharedLiveTvRelay'].checked, true);
        assert.match(nodes['.liveRoutingSummary'].textContent, /^HLS.*play directly/);
        nodes['.chkSharedLiveTvRelay'].checked = false;
        nodes['.selOutputFormat'].value = 'ts';
        renderers.updateLiveRoutingControls(view);
        assert.equal(nodes['.chkLiveTvDirectPlay'].disabled, false);
        assert.equal(nodes['.chkAdaptiveHlsFallback'].disabled, false);
        assert.equal(nodes['.txtAdaptiveHlsOverrideMinutes'].disabled, false);
        assert.match(nodes['.liveRoutingSummary'].textContent, /Adaptive HLS fallback is enabled/);
        assert.ok(source.includes('config.EnableSharedLiveTvRelay !== false'));
        assert.ok(source.includes("config.EnableSharedLiveTvRelay = view.querySelector('.chkSharedLiveTvRelay').checked"));
        const html = fs.readFileSync(path.join(__dirname, '../Emby.Xtream.Plugin/Configuration/Web/config.html'), 'utf8');
        assert.ok(html.includes('class="chkSharedLiveTvRelay"'));
    }],
    ['legacy filters and mode switches refresh only when the effective lineup changes', () => {
        const { getLiveCategoryMode: mode, captureLiveRefreshSettings: snapshot, liveRefreshSettingsChanged: changed } = renderers;
        assert.equal(mode({ SelectedLiveCategoryIds: [7] }), 'selected');
        assert.equal(mode({ SelectedLiveCategoryIds: [] }), 'all');
        assert.equal(mode({ LiveCategoryMode: 'selected', SelectedLiveCategoryIds: [] }), 'selected');
        assert.equal(mode({ LiveCategoryMode: 'all', SelectedLiveCategoryIds: [7] }), 'all');
        assert.equal(changed(snapshot({ SelectedLiveCategoryIds: [7] }),
            snapshot({ LiveCategoryMode: 'selected', SelectedLiveCategoryIds: [7] })), false);
        assert.equal(changed(snapshot({ LiveCategoryMode: 'all' }), snapshot({ LiveCategoryMode: 'selected' })), true);
        assert.equal(changed(snapshot({ LiveCategoryMode: 'all', SelectedLiveCategoryIds: [7] }),
            snapshot({ LiveCategoryMode: 'all', SelectedLiveCategoryIds: [8] })), false);
    }],
    ['excluded-only search hides rows without mutating saved or unavailable selections', () => {
        const boxes = ['Locals', 'Locals Backup', 'Sports'].map((name, index) => {
            const container = { textContent: name, style: {} };
            return { checked: index !== 1, closest: () => container, getAttribute: () => String(index + 7) };
        });
        const nodes = {
            '.selLiveCategoryMode': { value: 'selected' },
            '.liveCategoryEditor': { style: {} }, '.liveCategorySelectionSummary': {},
            '.btnLoadCategories': {}, '.btnSelectAllCategories': {}, '.btnDeselectAllCategories': {},
            '.liveCategorySearch': { value: 'Locals' }, '.chkShowExcludedLiveCategories': { checked: true },
        };
        const instance = {
            view: { querySelector: s => nodes[s], querySelectorAll: s =>
                s.endsWith(':checked') ? boxes.filter(b => b.checked) : boxes },
            loadedCategories: [7, 8, 9].map(CategoryId => ({ CategoryId })),
            selectedCategoryIds: [7, 9, 12]
        };
        renderers.updateLiveCategoryEditor(instance);
        assert.deepEqual(boxes.map(b => b.closest().style.display), ['none', '', 'none']);
        assert.match(nodes['.liveCategorySelectionSummary'].textContent, /2 of 3.*1 unavailable/);
        assert.deepEqual(Array.from(renderers.getSelectedCategoryIds(instance)), [7, 9, 12]);
        nodes['.selLiveCategoryMode'].value = 'all';
        renderers.updateLiveCategoryEditor(instance);
        assert.equal(nodes['.liveCategoryEditor'].style.display, 'none');
        assert.deepEqual(Array.from(renderers.getSelectedCategoryIds(instance)), [7, 9, 12]);
        nodes['.selLiveCategoryMode'].value = 'selected';
        boxes.forEach(b => { b.checked = false; });
        instance.selectedCategoryIds = [];
        renderers.updateLiveCategoryEditor(instance);
        assert.match(nodes['.liveCategorySelectionSummary'].textContent, /exposes no channels/);
        assert.equal(nodes['.btnDeselectAllCategories'].disabled, true);
    }],
    ['Live TV settings separate advanced playback, category modes, and troubleshooting', () => {
        const markup = fs.readFileSync(path.join(__dirname, '../Emby.Xtream.Plugin/Configuration/Web/config.html'), 'utf8');
        const live = markup.slice(markup.indexOf('class="tabPanel tabLiveTv"'), markup.indexOf('<!-- end tabLiveTv -->'));
        assert.match(live, /<summary>Advanced Playback<\/summary>[\s\S]*?Provider Direct Play[\s\S]*?Adaptive HLS Fallback[\s\S]*?<\/details>/);
        assert.match(live, /All categories[\s\S]*Selected categories[\s\S]*Show excluded only/);
        assert.match(live, /EPG \/ Guide Data[\s\S]*M3U Category Grouping[\s\S]*Channel &amp; Guide Cache Age/);
        assert.match(live, /<summary>Troubleshooting<\/summary>[\s\S]*?Refresh Channels &amp; Guide[\s\S]*?Clear Codec Cache[\s\S]*?Reload Channel Logos/);
    }],
    ['preparation uses its own counter instead of completed writes', () => {
        const display = renderers.getSyncProgressDisplay({ IsPreparing: true, Prepared: 50, PreparationTotal: 100, Completed: 0, Total: 92580 });
        assert.equal(display.percent, 50);
        assert.ok(display.detail.includes('50 / 100 prepared'));
    }],
    ['writing returns to real completed counts', () => {
        const display = renderers.getSyncProgressDisplay({ IsPreparing: false, Prepared: 100, PreparationTotal: 100, Completed: 5, Total: 20 });
        assert.equal(display.percent, 25);
        assert.ok(display.detail.includes('5 / 20'));
        assert.ok(!display.detail.includes('prepared'));
    }],
    ['legacy progress payloads still render', () => {
        const display = renderers.getSyncProgressDisplay({ Completed: 8, Total: 10, Failed: 0 });
        assert.equal(display.percent, 80);
        assert.ok(display.detail.includes('0 failed'));
    }],
    ['per-library progress shows and escapes the preparation phase', () => {
        const element = { innerHTML: '' };
        renderers.renderProgressBar(element, { Phase: 'Preparing movie metadata <test>', IsPreparing: true, Prepared: 1, PreparationTotal: 2, Completed: 0, Total: 20 });
        assert.ok(element.innerHTML.includes('Preparing movie metadata &lt;test&gt;'));
        assert.ok(element.innerHTML.includes('1 / 2 prepared'));
        assert.ok(element.innerHTML.includes('width:50%'));
    }],
    ['failure history exposes the cause without interpreting provider HTML', () => {
        const html = historyHtml({ Success: false, FailureReason: 'VOD category 82 failed: <img src=x onerror=alert(1)> timeout 30 seconds' });
        assert.ok(html.includes('VOD category 82 failed'));
        assert.ok(html.includes('&lt;img'));
        assert.ok(!html.includes('<img'));
        assert.ok(html.includes('Sync-level failure; no individual item failures were recorded.'));
    }],
    ['older failed history clearly identifies unrecorded causes', () => {
        const html = historyHtml({ Success: false });
        assert.ok(html.includes('No failure reason was recorded by this older plugin version'));
    }],
    ['successful history never renders stale failure details', () => {
        const html = historyHtml({ Success: true, FailureReason: 'obsolete failure' });
        assert.ok(!html.includes('obsolete failure'));
        assert.ok(!html.includes('sync-failure-reason'));
    }],
    ['empty and excessive stage counters stay bounded', () => {
        assert.equal(renderers.getSyncProgressDisplay({ IsPreparing: true, Prepared: 1, PreparationTotal: 0 }).percent, 0);
        assert.equal(renderers.getSyncProgressDisplay({ IsPreparing: true, Prepared: 101, PreparationTotal: 100 }).percent, 100);
        assert.equal(renderers.getSyncProgressDisplay({ IsPreparing: true, Prepared: -1, PreparationTotal: 100 }).percent, 0);
    }]
];
(async function () {
    for (const [name, run] of tests) {
        await run();
        console.log('PASS ' + name);
    }
    console.log('All ' + tests.length + ' dashboard regression tests passed.');
})().catch(error => { console.error(error); process.exitCode = 1; });
