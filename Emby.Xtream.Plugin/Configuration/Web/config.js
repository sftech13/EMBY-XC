define(['baseView', 'loading', 'emby-input', 'emby-select', 'emby-checkbox', 'emby-button'],
function (BaseView, loading) {
    'use strict';

    var pluginId = 'ff489847-080b-475c-99fc-f448db175b56';

    function stripRoot(val, root) {
        val = (val || '').trim();
        root = (root || '').replace(/\/+$/, '');
        if (root && val.startsWith(root + '/')) return val.slice(root.length + 1);
        if (root && val === root) return '';
        return val;
    }

    function libraryPathHint(root, folder) {
        if (!root || /^(?:[\\/]|[a-z]:[\\/])/i.test(folder)) return folder;
        var separator = /^(?:[a-z]:[\\/]|\\\\)/i.test(root) ? '\\' : '/';
        return root + (/[\\/]$/.test(root) ? '' : separator) + folder;
    }

    function refreshSubfolderHints(view) {
        var root = (view.querySelector('.txtStrmLibraryPath').value || '').trim();
        var pairs = [
            ['.txtMovieRootFolderName',           '.movieSubfolderHint'],
            ['.txtDocumentaryRootFolderName',     '.documentarySubfolderHint'],
            ['.txtSeriesRootFolderName',          '.seriesSubfolderHint'],
            ['.txtDocuSeriesRootFolderName',      '.docuSeriesSubfolderHint'],
        ];
        pairs.forEach(function (p) {
            var input = view.querySelector(p[0]);
            var hint  = view.querySelector(p[1]);
            if (!input || !hint) return;
            var val = (input.value || '').trim();
            if (!val) { hint.textContent = ''; return; }
            hint.textContent = libraryPathHint(root, val);
        });
        ['Movies', 'Documentaries', 'Series', 'DocuSeries'].forEach(function (tab, i) {
            var output = view.querySelector('.tab' + tab + ' .libraryOutputRoot');
            var hint = view.querySelector(pairs[i][1]);
            if (output && hint) output.textContent = hint.textContent || 'See Settings → Library Paths';
        });
    }

    // Use the CSS variable reference directly — the browser resolves it natively.
    // getPropertyValue() returns the *declared* value (e.g. "var(--x)"), not the resolved
    // color, so attempting to parse it in JS always fails. Instead we pass the CSS var
    // string as-is; inline style="color:var(--xt-accent)" is valid in all modern browsers.
    var accentColor = 'var(--xt-accent)';

    function View(view, params) {
        BaseView.apply(this, arguments);

        initializeDocumentaryPanels(view);

        // Fix spacing between path validation result and Smart Skip checkbox.
        // Direct style assignment overrides any inline styles from cached HTML.
        (function () {
            var valDiv = view.querySelector('.strmPathValidationResult');
            if (valDiv) {
                valDiv.style.cssText = 'margin-top:0.25em; margin-bottom:1.2em; font-size:0.9em;';
                var next = valDiv.nextElementSibling;
                if (next) next.style.marginTop = '';
            }
        }());

        this.loadedCategories = [];
        this.selectedCategoryIds = [];
        this.loadedVodCategories = [];
        this.selectedVodCategoryIds = [];
        this.loadedDocumentaryCategories = [];
        this.selectedDocumentaryCategoryIds = [];
        this.loadedSeriesCategories = [];
        this.selectedSeriesCategoryIds = [];
        this.loadedDocuSeriesCategories = [];
        this.selectedDocuSeriesCategoryIds = [];
        var self = this;

        view.querySelector('.xtreamConfigForm').addEventListener('submit', function (e) {
            e.preventDefault();
            saveConfig(self);
        });

        view.querySelector('.chkEnableNameCleaning').addEventListener('change', function () {
            updateNameCleaningVisibility(view);
        });

        view.querySelector('.chkEnableTmdbFolderNaming').addEventListener('change', function () {
            updateTmdbVisibility(view);
        });

        view.querySelector('.selectEpgSource').addEventListener('change', function () {
            updateEpgVisibility(view);
        });

        view.querySelector('.chkEnableLiveTv').addEventListener('change', function () {
            updateLiveTvVisibility(view);
        });

        view.querySelector('.chkSyncMovies').addEventListener('change', function () {
            updateVodMovieVisibility(view);
            updateAutoSyncVisibility(view);
        });

        view.querySelector('.chkSyncDocumentaries').addEventListener('change', function () {
            updateDocumentaryVisibility(view);
            updateAutoSyncVisibility(view);
        });
        view.querySelector('.chkEnableGenreBasedLibraryRouting').addEventListener('change', function () {
            crossDisableVodCategories(view);
            crossDisableSeriesCategories(view);
            updateGenreRoutingNotices(view);
        });

        view.querySelector('.chkSyncSeries').addEventListener('change', function () {
            updateSeriesVisibility(view);
            updateAutoSyncVisibility(view);
        });

        view.querySelector('.chkSyncDocuSeries').addEventListener('change', function () {
            updateDocuSeriesVisibility(view);
            updateAutoSyncVisibility(view);
        });

        view.querySelector('.selMovieFolderMode').addEventListener('change', function () {
            updateFoldersVisibility(view, 'movie');
        });

        view.querySelector('.selDocumentaryFolderMode').addEventListener('change', function () {
            updateFoldersVisibility(view, 'documentary');
        });

        view.querySelector('.selSeriesFolderMode').addEventListener('change', function () {
            updateFoldersVisibility(view, 'series');
        });

        view.querySelector('.selDocuSeriesFolderMode').addEventListener('change', function () {
            updateFoldersVisibility(view, 'docuSeries');
        });

        view.querySelector('.chkAutoSyncEnabled').addEventListener('change', function () {
            updateAutoSyncVisibility(view);
        });

        view.querySelector('.selAutoSyncMode').addEventListener('change', function () {
            updateAutoSyncVisibility(view);
        });
        view.querySelector('.txtAutoSyncDailyTime').addEventListener('input', function () {
            updateAutoSyncVisibility(view);
        });

        view.querySelector('.btnAddMovieFolder').addEventListener('click', function () {
            addFolderEntry(view, 'movie', '', '', self.loadedVodCategories);
        });

        view.querySelector('.btnAddDocumentaryFolder').addEventListener('click', function () {
            addFolderEntry(view, 'documentary', '', '', self.loadedDocumentaryCategories);
        });

        view.querySelector('.btnAddSeriesFolder').addEventListener('click', function () {
            addFolderEntry(view, 'series', '', '', self.loadedSeriesCategories);
        });

        view.querySelector('.btnAddDocuSeriesFolder').addEventListener('click', function () {
            addFolderEntry(view, 'docuSeries', '', '', self.loadedDocuSeriesCategories);
        });

        view.querySelector('.txtStrmLibraryPath').addEventListener('blur', function () {
            validateStrmPath(view);
            refreshSubfolderHints(view);
        });

        var subFolderInputs = ['.txtMovieRootFolderName', '.txtDocumentaryRootFolderName', '.txtSeriesRootFolderName', '.txtDocuSeriesRootFolderName'];
        subFolderInputs.forEach(function (sel) {
            view.querySelector(sel).addEventListener('input', function () { refreshSubfolderHints(view); });
        });

        view.querySelector('.btnBrowseStrmPath').addEventListener('click', function () {
            openBrowser(view, '.txtStrmLibraryPath');
        });
        view.querySelector('.btnBrowseMovieRoot').addEventListener('click', function () {
            openBrowser(view, '.txtMovieRootFolderName');
        });
        view.querySelector('.btnBrowseDocumentaryRoot').addEventListener('click', function () {
            openBrowser(view, '.txtDocumentaryRootFolderName');
        });
        view.querySelector('.btnBrowseSeriesRoot').addEventListener('click', function () {
            openBrowser(view, '.txtSeriesRootFolderName');
        });
        view.querySelector('.btnBrowseDocuSeriesRoot').addEventListener('click', function () {
            openBrowser(view, '.txtDocuSeriesRootFolderName');
        });

        view.querySelector('.btnCloseBrowser').addEventListener('click', function () {
            closeBrowser(view);
        });

        view.querySelector('.btnBrowserCancel').addEventListener('click', function () {
            closeBrowser(view);
        });

        view.querySelector('.btnBrowserOk').addEventListener('click', function () {
            var modal = view.querySelector('.strmBrowserModal');
            var path = (modal.querySelector('.txtBrowserCurrentPath').value || '').trim();
            var targetSel = modal.getAttribute('data-target-field') || '.txtStrmLibraryPath';
            if (path) {
                view.querySelector(targetSel).value = path;
                if (targetSel === '.txtStrmLibraryPath') validateStrmPath(view);
            }
            closeBrowser(view);
        });

        view.querySelector('.txtBrowserCurrentPath').addEventListener('keydown', function (e) {
            if (e.key === 'Enter') { e.preventDefault(); browserNavigate(view, this.value.trim() || null); }
        });

        view.querySelector('.strmBrowserModal').addEventListener('click', function (e) {
            if (e.target === this) closeBrowser(view);
        });

        view.querySelector('.btnTestConnection').addEventListener('click', function () {
            testXtreamConnection(self);
        });

        view.querySelector('.btnTogglePassword').addEventListener('click', function () {
            var input = view.querySelector('.txtPassword');
            var showing = input.type === 'text';
            input.type = showing ? 'password' : 'text';
            this.textContent = showing ? 'Show password' : 'Hide password';
            this.setAttribute('aria-pressed', showing ? 'false' : 'true');
        });

        view.querySelector('.btnLoadCategories').addEventListener('click', function () {
            loadCategories(self);
        });

        view.querySelector('.btnSelectAllCategories').addEventListener('click', function () {
            toggleAllCategories(view, true);
            self.selectedCategoryIds = getSelectedCategoryIds(self);
            updateLiveCategoryEditor(self);
        });

        view.querySelector('.btnDeselectAllCategories').addEventListener('click', function () {
            toggleAllCategories(view, false);
            // This is an explicit reset, including selections not currently listed.
            self.selectedCategoryIds = [];
            updateLiveCategoryEditor(self);
        });
        view.querySelector('.selLiveCategoryMode').addEventListener('change', function () {
            updateLiveCategoryEditor(self);
            if (this.value === 'selected' && self.loadedCategories.length === 0) loadCategories(self);
        });
        view.querySelector('.chkShowExcludedLiveCategories').addEventListener('change', function () {
            applyLiveCategoryFilters(view);
        });
        view.querySelector('.liveCategorySearch').addEventListener('input', function () {
            applyLiveCategoryFilters(view);
        });

        view.querySelector('.btnRefreshCache').addEventListener('click', function () {
            refreshCache(view);
        });

        view.querySelector('.btnClearCodecCache').addEventListener('click', function () {
            clearCodecCache(view);
        });
        ['.chkSharedLiveTvRelay', '.selOutputFormat', '.chkAdaptiveHlsFallback', '.chkLiveTvDirectPlay'].forEach(function (selector) {
            view.querySelector(selector).addEventListener('change', function () { updateLiveRoutingControls(view); });
        });

        ['vod', 'documentary', 'series', 'docuSeries'].forEach(function (type) {
            var ui = libraryCategoryUi(type);
            view.querySelectorAll(ui.refresh).forEach(function (button) {
                button.addEventListener('click', function () { refreshLibraryCategories(self, ui.kind); });
            });
            view.querySelector(ui.selectAll).addEventListener('click', function () { toggleLibraryCategories(view, type, true); });
            view.querySelector(ui.deselectAll).addEventListener('click', function () { toggleLibraryCategories(view, type, false); });
        });
        view.querySelectorAll('.selMovieSourceMode, .selDocumentarySourceMode').forEach(function (select) {
            select.addEventListener('change', function () {
                crossDisableVodCategories(view);
                updateLibrarySourcePanels(view);
            });
        });
        view.querySelectorAll('.movieFoldersList, .documentaryFoldersList, .seriesFoldersList, .docuSeriesFoldersList')
            .forEach(function (list) {
                list.addEventListener('input', function () { updateLibrarySourcePanels(view); });
                list.addEventListener('change', function () { updateLibrarySourcePanels(view); });
            });

        // Sync buttons
        view.querySelector('.btnSyncMovies').addEventListener('click', function () {
            syncMovies(view);
        });

        view.querySelector('.btnSyncDocumentaries').addEventListener('click', function () {
            syncDocumentaries(view);
        });

        view.querySelector('.btnSyncSeries').addEventListener('click', function () {
            syncSeries(view);
        });

        view.querySelector('.btnSyncDocuSeries').addEventListener('click', function () {
            syncDocuSeries(view);
        });

        view.querySelector('.btnStopMovies').addEventListener('click', function () {
            stopSync(view, '.syncMoviesResult', 'Movies');
        });

        view.querySelector('.btnStopDocumentaries').addEventListener('click', function () {
            stopSync(view, '.syncDocumentariesResult', 'Documentaries');
        });

        view.querySelector('.btnStopSeries').addEventListener('click', function () {
            stopSync(view, '.syncSeriesResult', 'Series');
        });

        view.querySelector('.btnStopDocuSeries').addEventListener('click', function () {
            stopSync(view, '.syncDocuSeriesResult', 'DocuSeries');
        });

        // Delete content buttons
        // Selective delete buttons
        view.querySelector('.btnSelectiveDeleteMovies').addEventListener('click', function () {
            openSelectiveDelete(view, 'Movies');
        });
        view.querySelector('.btnSelectiveDeleteDocumentaries').addEventListener('click', function () {
            openSelectiveDelete(view, 'Documentaries');
        });
        view.querySelector('.btnSelectiveDeleteSeries').addEventListener('click', function () {
            openSelectiveDelete(view, 'Series');
        });
        view.querySelector('.btnSelectiveDeleteDocuSeries').addEventListener('click', function () {
            openSelectiveDelete(view, 'DocuSeries');
        });

        ['.chkCleanupOrphans', '.chkEnableOrphanPreview'].forEach(function (selector) {
            view.querySelector(selector).addEventListener('change', function () { updateOrphanCleanupControls(view); });
        });
        view.querySelector('.txtOrphanSafetyThreshold').addEventListener('input', function () {
            updateOrphanCleanupControls(view);
        });

        view.querySelector('.btnCommitOrphans').addEventListener('click', function () {
            commitPendingOrphans(view);
        });
        view.querySelector('.btnDismissOrphans').addEventListener('click', function () {
            dismissPendingOrphans(view);
        });

        // Dashboard sync all button
        view.querySelector('.btnDashboardSyncAll').addEventListener('click', function () {
            dashboardSyncAll(self);
        });

        view.querySelector('.btnDashboardRefreshGuide').addEventListener('click', function () {
            refreshCache(view, '.dashboardRefreshGuideResult');
        });

        // Retry failed items button
        view.querySelector('.btnRetryFailed').addEventListener('click', function () {
            retryFailed(view);
        });

        view.querySelector('.btnClearFailedItems').addEventListener('click', function () {
            clearFailedItems(view);
        });

        view.querySelector('.btnClearSyncHistory').addEventListener('click', function () {
            clearSyncHistory(view);
        });

        view.querySelector('.btnCheckUpdate').addEventListener('click', function () {
            checkPluginUpdate(view);
        });

        view.querySelector('.btnInstallUpdate').addEventListener('click', function () {
            installPluginUpdate(view);
        });

        // Download sanitized log button
        view.querySelector('.btnDownloadLog').addEventListener('click', function () {
            window.open(ApiClient.getUrl('XC2EMBY/Logs') + '?api_key=' + ApiClient.accessToken(), '_blank');
        });

        // Danger zone toggles (event delegation on form)
        view.querySelector('.xtreamConfigForm').addEventListener('click', function (e) {
            var header = e.target.closest('.danger-zone-header');
            if (!header) return;
            var zone = header.parentNode;
            zone.classList.toggle('open');
            var arrow = header.querySelector('.danger-zone-arrow');
            if (arrow) arrow.textContent = zone.classList.contains('open') ? '\u25BC' : '\u25B6';
        });

        // Category search filters
        setupCategorySearch(view, '.vodCategorySearch', '.vodCategoriesList');
        setupCategorySearch(view, '.documentaryCategorySearch', '.documentaryCategoriesList');
        setupCategorySearch(view, '.seriesCategorySearch', '.seriesCategoriesList');
        setupCategorySearch(view, '.docuSeriesCategorySearch', '.docuSeriesCategoriesList');

        // Category checkbox change — live count badge updates
        view.querySelector('.vodCategoriesContainer').addEventListener('change', function (e) {
            if (e.target.classList.contains('vodCategoryCheckbox')) {
                updateCategoryCountBadge(view, 'vod');
                crossDisableVodCategories(view);
                updateLibrarySourcePanels(view);
            }
        });
        view.querySelector('.documentaryCategoriesContainer').addEventListener('change', function (e) {
            if (e.target.classList.contains('documentaryCategoryCheckbox')) {
                updateCategoryCountBadge(view, 'documentary');
                crossDisableVodCategories(view);
                updateLibrarySourcePanels(view);
            }
        });
        view.querySelector('.seriesCategoriesContainer').addEventListener('change', function (e) {
            if (e.target.classList.contains('seriesCategoryCheckbox')) {
                updateCategoryCountBadge(view, 'series');
                crossDisableSeriesCategories(view);
                updateLibrarySourcePanels(view);
            }
        });
        view.querySelector('.docuSeriesCategoriesContainer').addEventListener('change', function (e) {
            if (e.target.classList.contains('docuSeriesCategoryCheckbox')) {
                updateCategoryCountBadge(view, 'docuSeries');
                crossDisableSeriesCategories(view);
                updateLibrarySourcePanels(view);
            }
        });
        view.querySelector('.categoriesContainer').addEventListener('change', function (e) {
            if (e.target.classList.contains('categoryCheckbox')) {
                self.selectedCategoryIds = getSelectedCategoryIds(self);
                updateLiveCategoryEditor(self);
            }
        });

        // Folder mode visual cards
        initFolderModeCards(view, 'movie');
        initFolderModeCards(view, 'documentary');
        initFolderModeCards(view, 'series');
        initFolderModeCards(view, 'docuSeries');

        // Empty-state "Go to Settings" button
        var btnGoToSettings = view.querySelector('.btnGoToSettings');
        if (btnGoToSettings) {
            btnGoToSettings.addEventListener('click', function () {
                switchTab(view, 'generic');
            });
        }

        // Tab buttons
        var tabBtns = view.querySelectorAll('.tabBtn');
        for (var i = 0; i < tabBtns.length; i++) {
            tabBtns[i].addEventListener('click', function () {
                var tab = this.getAttribute('data-tab');
                switchTab(view, tab);
                if (tab === 'dashboard') {
                    loadDashboard(view);
                }
                // Auto-load once per catalog family when no saved list is available.
                if ((tab === 'movies' || tab === 'documentaries') && self.loadedVodCategories.length === 0) {
                    refreshLibraryCategories(self, 'Vod');
                }
                if ((tab === 'series' || tab === 'docuSeries') && self.loadedSeriesCategories.length === 0) {
                    refreshLibraryCategories(self, 'Series');
                }
                if (tab === 'liveTv' && view.querySelector('.selLiveCategoryMode').value === 'selected' &&
                    self.loadedCategories.length === 0) {
                    loadCategories(self);
                }
            });
        }
        switchTab(view, 'dashboard');
    }

    function initializeDocumentaryPanels(view) {
        var movieSource = view.querySelector('.tabMovies');
        var docTarget = view.querySelector('.tabDocumentaries');
        if (movieSource && docTarget && !docTarget.innerHTML.trim()) {
            docTarget.innerHTML = movieSource.innerHTML
                .replace(/chkSyncMovies/g, 'chkSyncDocumentaries')
                .replace(/vodMovieSettings/g, 'documentarySettings')
                .replace(/selMovieFolderMode/g, 'selDocumentaryFolderMode')
                .replace(/selMovieSourceMode/g, 'selDocumentarySourceMode')
                .replace(/movieFolderModeCards/g, 'documentaryFolderModeCards')
                .replace(/movieSingleContainer/g, 'documentarySingleContainer')
                .replace(/btnLoadVodCategoriesMulti/g, 'btnLoadDocumentaryCategoriesMulti')
                .replace(/btnLoadVodCategories/g, 'btnLoadDocumentaryCategories')
                .replace(/vodCategoriesMultiStatus/g, 'documentaryCategoriesMultiStatus')
                .replace(/vodCategoriesStatus/g, 'documentaryCategoriesStatus')
                .replace(/btnSelectAllVodCategories/g, 'btnSelectAllDocumentaryCategories')
                .replace(/btnDeselectAllVodCategories/g, 'btnDeselectAllDocumentaryCategories')
                .replace(/vodCategorySearch/g, 'documentaryCategorySearch')
                .replace(/vodCategoryCountBadge/g, 'documentaryCategoryCountBadge')
                .replace(/vodCategoriesContainer/g, 'documentaryCategoriesContainer')
                .replace(/vodCategoriesLoading/g, 'documentaryCategoriesLoading')
                .replace(/vodCategoriesList/g, 'documentaryCategoriesList')
                .replace(/movieFoldersContainer/g, 'documentaryFoldersContainer')
                .replace(/movieFoldersList/g, 'documentaryFoldersList')
                .replace(/movieMultiFolderEmptyHint/g, 'documentaryMultiFolderEmptyHint')
                .replace(/btnAddMovieFolder/g, 'btnAddDocumentaryFolder')
                .replace(/btnSyncMovies/g, 'btnSyncDocumentaries')
                .replace(/btnStopMovies/g, 'btnStopDocumentaries')
                .replace(/syncMoviesResult/g, 'syncDocumentariesResult')
                .replace(/btnSelectiveDeleteMovies/g, 'btnSelectiveDeleteDocumentaries')
                .replace(/selectiveDeleteMoviesPanel/g, 'selectiveDeleteDocumentariesPanel')
                .replace(/vodCategoryCheckbox/g, 'documentaryCategoryCheckbox')
                .replace(/VOD Movies/g, 'Documentary Movies')
                .replace(/VOD movies/g, 'documentary movies')
                .replace(/movies/g, 'documentaries')
                .replace(/Movies/g, 'Documentaries')
                .replace(/Documentary Documentaries/g, 'Documentaries')
                .replace(/documentary documentaries/g, 'documentaries');
        }

        var seriesSource = view.querySelector('.tabSeries');
        var docuTarget = view.querySelector('.tabDocuSeries');
        if (seriesSource && docuTarget && !docuTarget.innerHTML.trim()) {
            docuTarget.innerHTML = seriesSource.innerHTML
                .replace(/chkSyncSeries/g, 'chkSyncDocuSeries')
                .replace(/seriesSettings/g, 'docuSeriesSettings')
                .replace(/selSeriesFolderMode/g, 'selDocuSeriesFolderMode')
                .replace(/seriesFolderModeCards/g, 'docuSeriesFolderModeCards')
                .replace(/seriesSingleContainer/g, 'docuSeriesSingleContainer')
                .replace(/btnLoadSeriesCategoriesMulti/g, 'btnLoadDocuSeriesCategoriesMulti')
                .replace(/btnLoadSeriesCategories/g, 'btnLoadDocuSeriesCategories')
                .replace(/seriesCategoriesMultiStatus/g, 'docuSeriesCategoriesMultiStatus')
                .replace(/seriesCategoriesStatus/g, 'docuSeriesCategoriesStatus')
                .replace(/btnSelectAllSeriesCategories/g, 'btnSelectAllDocuSeriesCategories')
                .replace(/btnDeselectAllSeriesCategories/g, 'btnDeselectAllDocuSeriesCategories')
                .replace(/seriesCategorySearch/g, 'docuSeriesCategorySearch')
                .replace(/seriesCategoryCountBadge/g, 'docuSeriesCategoryCountBadge')
                .replace(/seriesCategoriesContainer/g, 'docuSeriesCategoriesContainer')
                .replace(/seriesCategoriesLoading/g, 'docuSeriesCategoriesLoading')
                .replace(/seriesCategoriesList/g, 'docuSeriesCategoriesList')
                .replace(/seriesFoldersContainer/g, 'docuSeriesFoldersContainer')
                .replace(/seriesFoldersList/g, 'docuSeriesFoldersList')
                .replace(/seriesMultiFolderEmptyHint/g, 'docuSeriesMultiFolderEmptyHint')
                .replace(/btnAddSeriesFolder/g, 'btnAddDocuSeriesFolder')
                .replace(/btnSyncSeries/g, 'btnSyncDocuSeries')
                .replace(/btnStopSeries/g, 'btnStopDocuSeries')
                .replace(/syncSeriesResult/g, 'syncDocuSeriesResult')
                .replace(/btnSelectiveDeleteSeries/g, 'btnSelectiveDeleteDocuSeries')
                .replace(/selectiveDeleteSeriesPanel/g, 'selectiveDeleteDocuSeriesPanel')
                .replace(/seriesCategoryCheckbox/g, 'docuSeriesCategoryCheckbox')
                .replace(/Series \/ TV Shows/g, 'Docu Series')
                .replace(/series\/TV shows/g, 'documentary series')
                .replace(/series categories/g, 'docu series categories')
                .replace(/TV Shows/g, 'Docu Series')
                .replace(/Docu Docu Series/g, 'Docu Series')
                .replace(/docu docu series/g, 'docu series');
        }
    }

    Object.assign(View.prototype, BaseView.prototype);

    View.prototype.onResume = function (options) {
        BaseView.prototype.onResume.apply(this, arguments);
        loadConfig(this);
        loadDashboard(this.view);
    };

    View.prototype.onPause = function () {};

    // emby-checkbox uses a Polymer-based custom element that initialises lazily.
    // Setting .checked on an element inside a hidden panel (display:none) does not
    // trigger a visual re-render; the element renders from its HTML attribute when
    // the panel is first shown, ignoring the earlier programmatic assignment.
    // setChecked() updates BOTH the JS property AND the HTML attribute so the
    // element renders correctly regardless of panel visibility.
    function setChecked(el, value) {
        el.checked = value;
        if (value) {
            el.setAttribute('checked', '');
        } else {
            el.removeAttribute('checked');
        }
    }

    function loadConfig(instance) {
        loading.show();
        ApiClient.getPluginConfiguration(pluginId).then(function (config) {
            var view = instance.view;

            view.querySelector('.txtBaseUrl').value = config.BaseUrl || '';
            view.querySelector('.txtUsername').value = config.Username || '';
            view.querySelector('.txtPassword').value = config.Password || '';
            view.querySelector('.txtHttpUserAgent').value = config.HttpUserAgent || '';

            setChecked(view.querySelector('.chkEnableLiveTv'), config.EnableLiveTv !== false);
            view.querySelector('.selOutputFormat').value = config.LiveTvOutputFormat || 'ts';
            view.querySelector('.txtTunerCount').value = config.TunerCount > 0 ? config.TunerCount : 1;
            setChecked(view.querySelector('.chkLiveTvDirectPlay'), config.EnableLiveTvDirectPlay !== false);
            setChecked(view.querySelector('.chkSharedLiveTvRelay'), config.EnableSharedLiveTvRelay !== false);
            setChecked(view.querySelector('.chkAdaptiveHlsFallback'), !!config.EnableAdaptiveHlsFallback);
            view.querySelector('.txtAdaptiveHlsOverrideMinutes').value = config.AdaptiveHlsOverrideMinutes || 60;
            updateLiveRoutingControls(view);
            setChecked(view.querySelector('.chkClearLiveTvLogoCacheOnRefresh'), !!config.ClearLiveTvLogoCacheOnRefresh);
            setChecked(view.querySelector('.chkIncludeGroupTitle'), config.IncludeGroupTitleInM3U !== false);

            var epgVal = config.EpgSource;
            var epgNameToInt = { 'XtreamServer': '0', 'CustomUrl': '1', 'Disabled': '2' };
            view.querySelector('.selectEpgSource').value = epgNameToInt[epgVal] || (epgVal || 0).toString();
            view.querySelector('.txtCustomEpgUrl').value = config.CustomEpgUrl || '';
            view.querySelector('.txtCacheDurationMinutes').value = config.CacheDurationMinutes || 360;
            view.querySelector('.txtEpgDaysToFetch').value = config.EpgDaysToFetch || 2;
            view.querySelector('.txtEpgTimeShiftHours').value = clampEpgTimeShiftHours(config.EpgTimeShiftHours);

            instance.selectedCategoryIds = normalizeIdArray(config.SelectedLiveCategoryIds);
            view.querySelector('.selLiveCategoryMode').value = getLiveCategoryMode(config);

            // Unified name cleaning (drives both content + channel cleaning)
            var nameCleaningEnabled = !!config.EnableContentNameCleaning || !!config.EnableChannelNameCleaning;
            setChecked(view.querySelector('.chkEnableNameCleaning'), nameCleaningEnabled);
            var removeTerms = config.ContentRemoveTerms || '';
            if (!removeTerms && config.ChannelRemoveTerms) {
                removeTerms = config.ChannelRemoveTerms.split(',').map(function (t) { return t.trim(); }).filter(function (t) { return t; }).join('\n');
            }
            view.querySelector('.txtRemoveTerms').value = removeTerms;

            // Pre-parse cached categories so folder cards render correctly from the start
            var cachedVodCats = null;
            if (config.CachedVodCategories) {
                try { cachedVodCats = JSON.parse(config.CachedVodCategories); } catch (e) {}
            }
            var cachedSeriesCats = null;
            if (config.CachedSeriesCategories) {
                try { cachedSeriesCats = JSON.parse(config.CachedSeriesCategories); } catch (e) {}
            }

            // VOD Movies
            setChecked(view.querySelector('.chkSyncMovies'), !!config.SyncMovies);
            var movieMode = config.MovieFolderMode || 'single';
            if (movieMode === 'multiple') movieMode = 'custom';
            view.querySelector('.selMovieFolderMode').value = movieMode;
            loadFolderEntries(view, 'movie', config.MovieFolderMappings || '', cachedVodCats);
            instance.selectedVodCategoryIds = config.SelectedVodCategoryIds || [];
            view.querySelector('.selMovieSourceMode').value = resolveVodCategoryMode(config.VodCategoryMode, instance.selectedVodCategoryIds);

            // Documentary Movies
            setChecked(view.querySelector('.chkSyncDocumentaries'), !!config.SyncDocumentaries);
            var documentaryMode = config.DocumentaryFolderMode || 'single';
            if (documentaryMode === 'multiple') documentaryMode = 'custom';
            view.querySelector('.selDocumentaryFolderMode').value = documentaryMode;
            loadFolderEntries(view, 'documentary', config.DocumentaryFolderMappings || '', cachedVodCats);
            instance.selectedDocumentaryCategoryIds = config.SelectedDocumentaryCategoryIds || [];
            view.querySelector('.selDocumentarySourceMode').value = resolveVodCategoryMode(config.DocumentaryCategoryMode, instance.selectedDocumentaryCategoryIds);

            // Series
            setChecked(view.querySelector('.chkSyncSeries'), !!config.SyncSeries);
            var seriesMode = config.SeriesFolderMode || 'single';
            if (seriesMode === 'multiple') seriesMode = 'custom';
            view.querySelector('.selSeriesFolderMode').value = seriesMode;
            loadFolderEntries(view, 'series', config.SeriesFolderMappings || '', cachedSeriesCats);
            instance.selectedSeriesCategoryIds = config.SelectedSeriesCategoryIds || [];

            // Docu Series
            setChecked(view.querySelector('.chkSyncDocuSeries'), !!config.SyncDocuSeries);
            var docuSeriesMode = config.DocuSeriesFolderMode || 'single';
            if (docuSeriesMode === 'multiple') docuSeriesMode = 'custom';
            view.querySelector('.selDocuSeriesFolderMode').value = docuSeriesMode;
            loadFolderEntries(view, 'docuSeries', config.DocuSeriesFolderMappings || '', cachedSeriesCats);
            instance.selectedDocuSeriesCategoryIds = config.SelectedDocuSeriesCategoryIds || [];

            // Sync settings
            var strmRoot = config.StrmLibraryPath || '';
            view.querySelector('.txtStrmLibraryPath').value = strmRoot;
            view.querySelector('.txtMovieRootFolderName').value = stripRoot(config.MovieRootFolderName || 'Movies', strmRoot);
            view.querySelector('.txtDocumentaryRootFolderName').value = stripRoot(config.DocumentaryRootFolderName || 'Documentaries', strmRoot);
            view.querySelector('.txtSeriesRootFolderName').value = stripRoot(config.SeriesRootFolderName || 'TV Shows', strmRoot);
            view.querySelector('.txtDocuSeriesRootFolderName').value = stripRoot(config.DocuSeriesRootFolderName || 'Docu Series', strmRoot);
            validateStrmPath(view);
            refreshSubfolderHints(view);
            setChecked(view.querySelector('.chkSmartSkipExisting'), config.SmartSkipExisting !== false);
            setChecked(view.querySelector('.chkEnableGenreBasedLibraryRouting'), !!config.EnableGenreBasedLibraryRouting);
            setChecked(view.querySelector('.chkPreferCompleteVodCatalog'), !!config.PreferCompleteVodCatalog);
            view.querySelector('.txtSyncParallelism').value = config.SyncParallelism || 3;
            setChecked(view.querySelector('.chkCleanupOrphans'), !!config.CleanupOrphans);
            view.querySelector('.txtOrphanSafetyThreshold').value = orphanThresholdPercent(config.OrphanSafetyThreshold);
            setChecked(view.querySelector('.chkEnableOrphanPreview'), !!config.EnableOrphanPreview);
            updateOrphanCleanupControls(view);
            setChecked(view.querySelector('.chkEnableNfoFiles'), !!config.EnableNfoFiles);
            setChecked(view.querySelector('.chkEnableLocalMediaFilter'), !!config.EnableLocalMediaFilter);

            // Auto-sync schedule
            setChecked(view.querySelector('.chkAutoSyncEnabled'), !!config.AutoSyncEnabled);
            view.querySelector('.selAutoSyncMode').value = config.AutoSyncMode || 'interval';
            view.querySelector('.txtAutoSyncIntervalHours').value = config.AutoSyncIntervalHours || 24;
            view.querySelector('.txtAutoSyncDailyTime').value = config.AutoSyncDailyTime || '03:00';
            updateAutoSyncVisibility(view);

            // Metadata ID naming (unified)
            var metadataIdEnabled = !!config.EnableTmdbFolderNaming || !!config.EnableSeriesIdFolderNaming;
            setChecked(view.querySelector('.chkEnableTmdbFolderNaming'), metadataIdEnabled);
            var fallbackEnabled = !!config.EnableTmdbFallbackLookup || !!config.EnableSeriesMetadataLookup;
            setChecked(view.querySelector('.chkEnableTmdbFallbackLookup'), fallbackEnabled);
            view.querySelector('.txtTvdbFolderIdOverrides').value = config.TvdbFolderIdOverrides || '';

            updateTmdbVisibility(view);
            updateNameCleaningVisibility(view);
            updateLiveTvVisibility(view);
            updateEpgVisibility(view);
            updateVodMovieVisibility(view);
            updateDocumentaryVisibility(view);
            updateSeriesVisibility(view);
            updateDocuSeriesVisibility(view);
            updateGenreRoutingNotices(view);
            updateFoldersVisibility(view, 'movie');
            updateFoldersVisibility(view, 'documentary');
            updateFoldersVisibility(view, 'series');
            updateFoldersVisibility(view, 'docuSeries');

            // Sync folder mode card visuals to loaded select values
            syncFolderModeCards(view, 'movie');
            syncFolderModeCards(view, 'documentary');
            syncFolderModeCards(view, 'series');
            syncFolderModeCards(view, 'docuSeries');

            // Health bar, auto-sync line, empty-state
            renderHealthBar(view, config);
            renderAutoSyncDashboardLine(view, config);
            updateDashboardEmptyState(view, config);

            loading.hide();

            // Load cached categories from config (instant, no API call)
            loadCachedCategories(instance, config);
        }).catch(function (err) {
            loading.hide();
            console.error('XC2EMBY: failed to load plugin configuration', err);
        });
    }

    function saveConfig(instance) {
        loading.show();
        ApiClient.getPluginConfiguration(pluginId).then(function (config) {
            var view = instance.view;
            var previousLiveSettings = captureLiveRefreshSettings(config);
            var connection = connectionTestPayload(view);
            if (connection.BaseUrl === config.BaseUrl && connection.Username === config.Username &&
                connection.Password === config.Password && connection.HttpUserAgent === (config.HttpUserAgent || '')) {
                if (instance.refreshedVodCategories) config.CachedVodCategories = JSON.stringify(instance.refreshedVodCategories);
                if (instance.refreshedSeriesCategories) config.CachedSeriesCategories = JSON.stringify(instance.refreshedSeriesCategories);
            }

            config.BaseUrl = view.querySelector('.txtBaseUrl').value.replace(/\/+$/, '');
            config.Username = view.querySelector('.txtUsername').value;
            config.Password = view.querySelector('.txtPassword').value;
            config.HttpUserAgent = view.querySelector('.txtHttpUserAgent').value;

            config.EnableLiveTv = view.querySelector('.chkEnableLiveTv').checked;
            config.LiveTvOutputFormat = view.querySelector('.selOutputFormat').value;
            config.TunerCount = Math.max(1, parseInt(view.querySelector('.txtTunerCount').value, 10) || 1);
            config.IncludeAdultChannels = false;
            config.EnableLiveTvDirectPlay = view.querySelector('.chkLiveTvDirectPlay').checked;
            config.EnableSharedLiveTvRelay = view.querySelector('.chkSharedLiveTvRelay').checked;
            config.EnableAdaptiveHlsFallback = view.querySelector('.chkAdaptiveHlsFallback').checked;
            config.AdaptiveHlsOverrideMinutes = Math.max(5, Math.min(1440,
                parseInt(view.querySelector('.txtAdaptiveHlsOverrideMinutes').value, 10) || 60));
            config.ClearLiveTvLogoCacheOnRefresh = view.querySelector('.chkClearLiveTvLogoCacheOnRefresh').checked;
            config.IncludeGroupTitleInM3U = view.querySelector('.chkIncludeGroupTitle').checked;

            config.EpgSource = parseInt(view.querySelector('.selectEpgSource').value, 10);
            config.CustomEpgUrl = view.querySelector('.txtCustomEpgUrl').value.trim();
            config.CacheDurationMinutes = parseInt(view.querySelector('.txtCacheDurationMinutes').value, 10) || 360;
            config.EpgDaysToFetch = parseInt(view.querySelector('.txtEpgDaysToFetch').value, 10) || 2;
            config.EpgTimeShiftHours = clampEpgTimeShiftHours(view.querySelector('.txtEpgTimeShiftHours').value);

            config.LiveCategoryMode = view.querySelector('.selLiveCategoryMode').value === 'selected' ? 'selected' : 'all';
            var selectedLiveCategoryIds = getSelectedCategoryIds(instance);
            config.SelectedLiveCategoryIds = selectedLiveCategoryIds;
            instance.selectedCategoryIds = selectedLiveCategoryIds;

            // Unified name cleaning → both backend properties
            var nameCleaningOn = view.querySelector('.chkEnableNameCleaning').checked;
            var removeTermsVal = view.querySelector('.txtRemoveTerms').value;
            config.EnableContentNameCleaning = nameCleaningOn;
            config.EnableChannelNameCleaning = nameCleaningOn;
            config.ContentRemoveTerms = removeTermsVal;
            config.ChannelRemoveTerms = removeTermsVal.split('\n').map(function (t) { return t.trim(); }).filter(function (t) { return t; }).join(',');

            // VOD Movies
            config.SyncMovies = view.querySelector('.chkSyncMovies').checked;
            config.MovieFolderMode = view.querySelector('.selMovieFolderMode').value;
            config.MovieFolderMappings = serializeFolderEntries(view, 'movie');
            config.VodCategoryMode = config.MovieFolderMode === 'custom' ? 'selected' : view.querySelector('.selMovieSourceMode').value;
            var selectedVodCategoryIds = sourceCategoryIds(instance, 'vod');
            config.SelectedVodCategoryIds = selectedVodCategoryIds;
            instance.selectedVodCategoryIds = selectedVodCategoryIds;

            // Documentary Movies
            config.SyncDocumentaries = view.querySelector('.chkSyncDocumentaries').checked;
            config.DocumentaryFolderMode = view.querySelector('.selDocumentaryFolderMode').value;
            config.DocumentaryFolderMappings = serializeFolderEntries(view, 'documentary');
            config.DocumentaryCategoryMode = config.DocumentaryFolderMode === 'custom' ? 'selected' : view.querySelector('.selDocumentarySourceMode').value;
            var selectedDocumentaryCategoryIds = sourceCategoryIds(instance, 'documentary');
            config.SelectedDocumentaryCategoryIds = selectedDocumentaryCategoryIds;
            instance.selectedDocumentaryCategoryIds = selectedDocumentaryCategoryIds;

            // Series
            config.SyncSeries = view.querySelector('.chkSyncSeries').checked;
            config.SeriesFolderMode = view.querySelector('.selSeriesFolderMode').value;
            config.SeriesFolderMappings = serializeFolderEntries(view, 'series');
            var selectedSeriesCategoryIds = sourceCategoryIds(instance, 'series');
            config.SelectedSeriesCategoryIds = selectedSeriesCategoryIds;
            instance.selectedSeriesCategoryIds = selectedSeriesCategoryIds;

            // Docu Series
            config.SyncDocuSeries = view.querySelector('.chkSyncDocuSeries').checked;
            config.DocuSeriesFolderMode = view.querySelector('.selDocuSeriesFolderMode').value;
            config.DocuSeriesFolderMappings = serializeFolderEntries(view, 'docuSeries');
            var selectedDocuSeriesCategoryIds = sourceCategoryIds(instance, 'docuSeries');
            config.SelectedDocuSeriesCategoryIds = selectedDocuSeriesCategoryIds;
            instance.selectedDocuSeriesCategoryIds = selectedDocuSeriesCategoryIds;

            // Sync settings
            config.StrmLibraryPath = view.querySelector('.txtStrmLibraryPath').value.trim() || config.StrmLibraryPath || '';
            config.MovieRootFolderName = (view.querySelector('.txtMovieRootFolderName').value || 'Movies').trim() || 'Movies';
            config.DocumentaryRootFolderName = (view.querySelector('.txtDocumentaryRootFolderName').value || 'Documentaries').trim() || 'Documentaries';
            config.SeriesRootFolderName = (view.querySelector('.txtSeriesRootFolderName').value || 'TV Shows').trim() || 'TV Shows';
            config.DocuSeriesRootFolderName = (view.querySelector('.txtDocuSeriesRootFolderName').value || 'Docu Series').trim() || 'Docu Series';
            config.SmartSkipExisting = view.querySelector('.chkSmartSkipExisting').checked;
            config.EnableGenreBasedLibraryRouting = view.querySelector('.chkEnableGenreBasedLibraryRouting').checked;
            config.PreferCompleteVodCatalog = view.querySelector('.chkPreferCompleteVodCatalog').checked;
            config.SyncParallelism = parseInt(view.querySelector('.txtSyncParallelism').value, 10) || 3;
            config.CleanupOrphans = view.querySelector('.chkCleanupOrphans').checked;
            config.OrphanSafetyThreshold = readOrphanThreshold(view.querySelector('.txtOrphanSafetyThreshold').value,
                config.OrphanSafetyThreshold);
            config.EnableOrphanPreview = view.querySelector('.chkEnableOrphanPreview').checked;
            config.EnableNfoFiles = view.querySelector('.chkEnableNfoFiles').checked;
            config.EnableLocalMediaFilter = view.querySelector('.chkEnableLocalMediaFilter').checked;

            // Auto-sync schedule
            config.AutoSyncEnabled = view.querySelector('.chkAutoSyncEnabled').checked;
            config.AutoSyncMode = view.querySelector('.selAutoSyncMode').value;
            config.AutoSyncIntervalHours = parseInt(view.querySelector('.txtAutoSyncIntervalHours').value, 10) || 24;
            config.AutoSyncDailyTime = view.querySelector('.txtAutoSyncDailyTime').value || '03:00';

            // Metadata ID naming (unified → both backend properties)
            var metadataIdOn = view.querySelector('.chkEnableTmdbFolderNaming').checked;
            config.EnableTmdbFolderNaming = metadataIdOn;
            config.EnableSeriesIdFolderNaming = metadataIdOn;
            var fallbackOn = view.querySelector('.chkEnableTmdbFallbackLookup').checked;
            config.EnableTmdbFallbackLookup = fallbackOn;
            config.EnableSeriesMetadataLookup = fallbackOn;
            config.TvdbFolderIdOverrides = view.querySelector('.txtTvdbFolderIdOverrides').value;

            var refreshLiveGuide = liveRefreshSettingsChanged(previousLiveSettings, captureLiveRefreshSettings(config));

            ApiClient.updatePluginConfiguration(pluginId, config).then(function () {
                // Updating the plugin configuration can cause Emby to reload this page.
                // Persist the scheduled-task triggers first so that navigation cannot
                // interrupt the requests and leave Auto-Sync enabled with no schedule.
                return applyScheduleToTasks(view, config, ApiClient);
            }).then(function () {
                loading.hide();
                if (refreshLiveGuide) {
                    refreshCache(view);
                }
                Dashboard.processPluginConfigurationUpdateResult();
            }).catch(function (err) {
                loading.hide();
                console.error('XC2EMBY: configuration or scheduled-task update failed', err);
                Dashboard.alert('XC2EMBY settings or scheduled tasks could not be updated. Check the browser console and Emby log.');
            });
        }).catch(function (err) {
            loading.hide();
            console.error('XC2EMBY: getPluginConfiguration failed', err);
            Dashboard.alert('Failed to load configuration before saving. Try a hard refresh (Ctrl+Shift+R) and try again.');
        });
    }

    function normalizeEpgSource(val) {
        var nameToInt = { XtreamServer: 0, CustomUrl: 1, Disabled: 2 };
        if (typeof val === 'string' && nameToInt.hasOwnProperty(val)) return nameToInt[val];
        var n = parseInt(val, 10);
        return isNaN(n) ? 0 : n;
    }

    function clampEpgTimeShiftHours(val) {
        var hours = parseFloat(val);
        if (!isFinite(hours)) return 0;
        hours = Math.max(-12, Math.min(12, hours));
        return Math.round(hours * 2) / 2;
    }

    function captureLiveRefreshSettings(config) {
        var categoryMode = getLiveCategoryMode(config);
        return {
            enabled: config.EnableLiveTv !== false,
            categoryMode: categoryMode,
            categories: categoryMode === 'selected' ? normalizeIdArray(config.SelectedLiveCategoryIds) : [],
            outputFormat: config.LiveTvOutputFormat || 'ts',
            tunerCount: config.TunerCount || 1,
            directPlay: config.EnableLiveTvDirectPlay !== false,
            sharedRelay: config.EnableSharedLiveTvRelay !== false,
            includeGroupTitle: config.IncludeGroupTitleInM3U !== false,
            epgSource: normalizeEpgSource(config.EpgSource),
            customEpgUrl: config.CustomEpgUrl || '',
            cacheDurationMinutes: config.CacheDurationMinutes || 360,
            epgDaysToFetch: config.EpgDaysToFetch || 2,
            epgTimeShiftHours: clampEpgTimeShiftHours(config.EpgTimeShiftHours)
        };
    }

    function normalizeIdArray(ids) {
        var result = [];
        if (ids && ids.length) {
            for (var i = 0; i < ids.length; i++) {
                var id = parseInt(ids[i], 10);
                if (!isNaN(id)) result.push(id);
            }
        }
        result.sort(function (a, b) { return a - b; });
        return result;
    }

    function liveRefreshSettingsChanged(before, after) {
        if (!before || !after) return false;
        if (before.categoryMode !== after.categoryMode || !sameIdArray(before.categories, after.categories)) return true;
        return before.enabled !== after.enabled
            || before.outputFormat !== after.outputFormat
            || before.tunerCount !== after.tunerCount
            || before.directPlay !== after.directPlay
            || before.includeGroupTitle !== after.includeGroupTitle
            || before.epgSource !== after.epgSource
            || before.customEpgUrl !== after.customEpgUrl
            || before.cacheDurationMinutes !== after.cacheDurationMinutes
            || before.epgDaysToFetch !== after.epgDaysToFetch
            || before.epgTimeShiftHours !== after.epgTimeShiftHours;
    }

    function sameIdArray(left, right) {
        if (left.length !== right.length) return false;
        for (var i = 0; i < left.length; i++) {
            if (left[i] !== right[i]) return false;
        }
        return true;
    }

    function switchTab(view, tabName) {
        var panels = view.querySelectorAll('.tabPanel');
        for (var i = 0; i < panels.length; i++) {
            panels[i].style.display = 'none';
        }

        var btns = view.querySelectorAll('.tabBtn');
        for (var i = 0; i < btns.length; i++) {
            btns[i].style.opacity = '0.7';
            btns[i].style.borderBottomColor = 'transparent';
        }

        var panelMap = { dashboard: '.tabDashboard', generic: '.tabGeneric', movies: '.tabMovies', documentaries: '.tabDocumentaries', series: '.tabSeries', docuSeries: '.tabDocuSeries', liveTv: '.tabLiveTv' };
        var btnMap = { dashboard: '.tabBtnDashboard', generic: '.tabBtnGeneric', movies: '.tabBtnMovies', documentaries: '.tabBtnDocumentaries', series: '.tabBtnSeries', docuSeries: '.tabBtnDocuSeries', liveTv: '.tabBtnLiveTv' };

        var panel = view.querySelector(panelMap[tabName]);
        if (panel) panel.style.display = (tabName === 'generic' || tabName === 'liveTv') ? 'grid' : 'block';

        var btn = view.querySelector(btnMap[tabName]);
        if (btn) {
            btn.style.opacity = '1';
            btn.style.setProperty('border-bottom-color', accentColor);
        }

        // Hide Save button on Dashboard — nothing to save there
        var footer = view.querySelector('.stickyFooter');
        if (footer) footer.style.display = tabName === 'dashboard' ? 'none' : '';
    }

    function updateTmdbVisibility(view) {
        var enabled = view.querySelector('.chkEnableTmdbFolderNaming').checked;
        view.querySelector('.tmdbSettings').style.display = enabled ? '' : 'none';
    }

    function updateEpgVisibility(view) {
        var source = parseInt(view.querySelector('.selectEpgSource').value, 10);
        view.querySelector('.epgSettings').style.display = source !== 2 ? '' : 'none';
        view.querySelector('.epgCustomUrlSettings').style.display = source === 1 ? '' : 'none';
    }

    function updateNameCleaningVisibility(view) {
        var enabled = view.querySelector('.chkEnableNameCleaning').checked;
        view.querySelector('.nameCleaningSettings').style.display = enabled ? '' : 'none';
    }

    function updateLiveTvVisibility(view) {
        var enabled = view.querySelector('.chkEnableLiveTv').checked;
        var items = view.querySelectorAll('.liveTvSettings');
        for (var i = 0; i < items.length; i++) {
            items[i].style.display = enabled ? '' : 'none';
        }
    }

    function updateVodMovieVisibility(view) {
        var enabled = view.querySelector('.chkSyncMovies').checked;
        view.querySelector('.vodMovieSettings').style.display = enabled ? '' : 'none';
    }

    function updateDocumentaryVisibility(view) {
        var enabled = view.querySelector('.chkSyncDocumentaries').checked;
        view.querySelector('.documentarySettings').style.display = enabled ? '' : 'none';
    }

    function updateSeriesVisibility(view) {
        var enabled = view.querySelector('.chkSyncSeries').checked;
        view.querySelector('.seriesSettings').style.display = enabled ? '' : 'none';
    }

    function updateDocuSeriesVisibility(view) {
        var enabled = view.querySelector('.chkSyncDocuSeries').checked;
        view.querySelector('.docuSeriesSettings').style.display = enabled ? '' : 'none';
    }

    function updateFoldersVisibility(view, type) {
        var ui = folderUi(type);
        var mode = view.querySelector(ui.select).value;
        var isMulti = mode === 'custom';
        view.querySelector(ui.multi).style.display   = isMulti ? 'block' : 'none';
        view.querySelector(ui.list).style.display    = isMulti ? ''      : 'none';
        view.querySelector(ui.addBtn).style.display  = isMulti ? ''      : 'none';
        updateMultiFolderEmptyHints(view);
        updateLibrarySourcePanels(view);
    }

    function updateMultiFolderEmptyHints(view) {
        function one(type) {
            var ui = folderUi(type);
            var mode = view.querySelector(ui.select).value;
            var list = view.querySelector(ui.list);
            var hint = view.querySelector(ui.hint);
            if (!hint || !list) return;
            var isMulti = mode === 'custom';
            var hasCards = list.querySelectorAll('.folderCard').length > 0;
            hint.style.display = (isMulti && !hasCards) ? 'block' : 'none';
        }
        one('movie');
        one('documentary');
        one('series');
        one('docuSeries');
    }

    function readNumberInRange(value, min, max) {
        if (typeof value !== 'number' && (typeof value !== 'string' || !value.trim())) return null;
        var number = Number(value);
        return isFinite(number) && number >= min && number <= max ? number : null;
    }

    function orphanThresholdPercent(fraction) {
        var saved = readNumberInRange(fraction, 0, 1);
        return saved === null ? 20 : Number((saved * 100).toPrecision(12));
    }

    function readOrphanThreshold(value, savedFraction) {
        var entered = readNumberInRange(value, 0, 100);
        var saved = readNumberInRange(savedFraction, 0, 1);
        // Keep the original value if the form did not change it; invalid
        // or cleared input must never be interpreted as disabling the cap.
        if (entered === null || entered === orphanThresholdPercent(saved)) return saved === null ? 0.20 : saved;
        return entered / 100;
    }

    function updateOrphanCleanupControls(view) {
        var cleanupOn = view.querySelector('.chkCleanupOrphans').checked;
        var containers = view.querySelectorAll('.orphanThresholdContainer');
        for (var i = 0; i < containers.length; i++) containers[i].style.display = cleanupOn ? '' : 'none';
        var summary = view.querySelector('.orphanCleanupSummary');
        if (!cleanupOn) {
            summary.textContent = 'Orphan cleanup is off.';
            return;
        }
        var preview = view.querySelector('.chkEnableOrphanPreview').checked;
        var percent = readNumberInRange(view.querySelector('.txtOrphanSafetyThreshold').value, 0, 100);
        var mode = preview ? 'Preview before deleting' : 'Automatic orphan cleanup';
        var cap = percent === null ? 'enter a percentage from 0 to 100'
            : percent === 0 ? 'percentage cap disabled; other safeguards remain active'
            : 'block cleanup above ' + percent + '% where the cap applies';
        summary.textContent = mode + ' · ' + cap + '.';
    }

    function updateAutoSyncVisibility(v) {
        var enabled = v.querySelector('.chkAutoSyncEnabled').checked;
        v.querySelector('.autoSyncSettings').style.display = enabled ? '' : 'none';
        var mode = v.querySelector('.selAutoSyncMode').value;
        v.querySelector('.autoSyncIntervalContainer').style.display = mode === 'interval' ? '' : 'none';
        v.querySelector('.autoSyncDailyContainer').style.display    = mode === 'daily'    ? '' : 'none';
        var schedule = getDailySchedulePreview({
            AutoSyncEnabled: enabled,
            AutoSyncMode: mode,
            AutoSyncDailyTime: v.querySelector('.txtAutoSyncDailyTime').value,
            SyncMovies: v.querySelector('.chkSyncMovies').checked,
            SyncDocumentaries: v.querySelector('.chkSyncDocumentaries').checked,
            SyncSeries: v.querySelector('.chkSyncSeries').checked,
            SyncDocuSeries: v.querySelector('.chkSyncDocuSeries').checked
        });
        v.querySelector('.autoSyncSchedulePreview').textContent = !enabled || mode !== 'daily' ? ''
            : schedule.length ? 'Scheduled on Save (server local time): ' + schedule.join(' · ') +
                '. A task may wait for its paired library to finish.'
            : 'No libraries are enabled for auto-sync.';
    }

    // Stagger offsets (minutes) so each content type starts after the previous one.
    // Movies is the base time; each subsequent type is offset to avoid concurrent provider connections.
    var _syncTaskDefinitions = {
        'XtreamTunerSyncMovies':        { offset: 0,  enabled: 'SyncMovies',        label: 'Movies' },
        'XtreamTunerSyncDocumentaries': { offset: 30, enabled: 'SyncDocumentaries', label: 'Documentaries' },
        'XtreamTunerSyncSeries':        { offset: 60, enabled: 'SyncSeries',        label: 'TV Shows' },
        'XtreamTunerSyncDocuSeries':    { offset: 90, enabled: 'SyncDocuSeries',    label: 'Docu Series' }
    };

    function buildTriggersForTask(config, offsetMinutes) {
        if (!config.AutoSyncEnabled) return [];
        if (config.AutoSyncMode === 'daily') {
            var parts = (config.AutoSyncDailyTime || '03:00').split(':');
            var h = parseInt(parts[0], 10), m = parseInt(parts[1] || '0', 10);
            if (isNaN(h)) h = 3;
            if (isNaN(m)) m = 0;
            var baseSecs = h * 3600 + m * 60;
            var totalSecs = (baseSecs + offsetMinutes * 60) % 86400;
            return [{ Type: 'DailyTrigger', TimeOfDayTicks: totalSecs * 10000000 }];
        }
        var hours = Math.max(1, config.AutoSyncIntervalHours || 24);
        return [{ Type: 'IntervalTrigger', IntervalTicks: hours * 36000000000 }];
    }

    function getDailySchedulePreview(config) {
        if (!config.AutoSyncEnabled || config.AutoSyncMode !== 'daily') return [];
        function pad(n) { return (n < 10 ? '0' : '') + n; }
        return Object.keys(_syncTaskDefinitions).map(function (key) {
            return _syncTaskDefinitions[key];
        }).filter(function (task) {
            return config[task.enabled];
        }).map(function (task) {
            // Use the trigger builder so the preview cannot drift from what
            // is sent to Emby, including across midnight.
            var minutes = buildTriggersForTask(config, task.offset)[0].TimeOfDayTicks / 600000000;
            return task.label + ' ' + pad(Math.floor(minutes / 60)) + ':' + pad(minutes % 60);
        });
    }

    function applyScheduleToTasks(view, config, apiClient) {
        return apiClient.ajax({
            url: apiClient.getUrl('ScheduledTasks'),
            type: 'GET',
            dataType: 'json'
        }).then(function (response) {
                // Emby versions differ here: some return the task array directly,
                // while others wrap it in an Items property. ajax() may also return
                // JSON text when a client ignores dataType.
                if (typeof response === 'string') {
                    response = JSON.parse(response);
                }
                var tasks = Array.isArray(response) ? response : response && response.Items;
                if (!Array.isArray(tasks)) {
                    throw new Error('Unexpected ScheduledTasks response from Emby');
                }

                var syncTasks = tasks.filter(function (task) {
                    return task.Category === 'XC2EMBY' &&
                        Object.prototype.hasOwnProperty.call(_syncTaskDefinitions, task.Key);
                });

                var expectedKeys = Object.keys(_syncTaskDefinitions);
                var foundKeys = syncTasks.map(function (task) { return task.Key; });
                var missingKeys = expectedKeys.filter(function (key) {
                    return foundKeys.indexOf(key) === -1;
                });
                if (missingKeys.length) {
                    throw new Error('XC2EMBY scheduled task(s) not found: ' + missingKeys.join(', '));
                }

                return Promise.all(syncTasks.map(function (task) {
                    var triggers = buildTriggersForTask(config, _syncTaskDefinitions[task.Key].offset);
                    return apiClient.ajax({
                        url: apiClient.getUrl('ScheduledTasks/' + task.Id + '/Triggers'),
                        type: 'POST',
                        contentType: 'application/json',
                        data: JSON.stringify(triggers)
                    });
                }));
            });
    }

    // ---- Folder card management (for Multiple Folders mode) ----

    function folderUi(type) {
        var map = {
            movie: {
                select: '.selMovieFolderMode', single: '.movieSingleContainer', multi: '.movieFoldersContainer',
                list: '.movieFoldersList', addBtn: '.btnAddMovieFolder', hint: '.movieMultiFolderEmptyHint',
                cards: '.movieFolderModeCards'
            },
            documentary: {
                select: '.selDocumentaryFolderMode', single: '.documentarySingleContainer', multi: '.documentaryFoldersContainer',
                list: '.documentaryFoldersList', addBtn: '.btnAddDocumentaryFolder', hint: '.documentaryMultiFolderEmptyHint',
                cards: '.documentaryFolderModeCards'
            },
            series: {
                select: '.selSeriesFolderMode', single: '.seriesSingleContainer', multi: '.seriesFoldersContainer',
                list: '.seriesFoldersList', addBtn: '.btnAddSeriesFolder', hint: '.seriesMultiFolderEmptyHint',
                cards: '.seriesFolderModeCards'
            },
            docuSeries: {
                select: '.selDocuSeriesFolderMode', single: '.docuSeriesSingleContainer', multi: '.docuSeriesFoldersContainer',
                list: '.docuSeriesFoldersList', addBtn: '.btnAddDocuSeriesFolder', hint: '.docuSeriesMultiFolderEmptyHint',
                cards: '.docuSeriesFolderModeCards'
            }
        };
        return map[type];
    }

    function addFolderEntry(view, type, name, checkedIdsStr, categories) {
        var ui = folderUi(type);
        var list = view.querySelector(ui.list);

        var card = document.createElement('div');
        card.className = 'folderCard';
        card.setAttribute('data-checked-ids', checkedIdsStr || '');
        card.style.cssText = 'background:rgba(128,128,128,0.04); border:1px solid rgba(128,128,128,0.15); border-radius:8px; padding:1.2em 1.4em; margin-bottom:1em;';

        // Header: name input + remove button
        var header = document.createElement('div');
        header.style.cssText = 'display:flex; gap:0.5em; align-items:center; margin-bottom:0.5em;';

        var nameInput = document.createElement('input');
        nameInput.type = 'text';
        nameInput.className = 'folderCardName';
        nameInput.placeholder = 'e.g. Drama';
        nameInput.value = name;
        nameInput.style.cssText = 'flex:1; padding:0.5em 0.8em; background:transparent; border:1px solid rgba(128,128,128,0.25); border-radius:4px; color:inherit; font-size:1em;';

        var removeBtn = document.createElement('button');
        removeBtn.type = 'button';
        removeBtn.textContent = 'Remove';
        removeBtn.style.cssText = 'background:#c0392b; color:white; border:none; border-radius:4px; padding:0.5em 1em; cursor:pointer; font-size:0.9em;';
        removeBtn.addEventListener('click', function () {
            card.parentNode.removeChild(card);
            updateMultiFolderEmptyHints(view);
            updateLibrarySourcePanels(view);
        });

        header.appendChild(nameInput);
        header.appendChild(removeBtn);
        card.appendChild(header);

        // Category checkboxes container
        var catContainer = document.createElement('div');
        catContainer.className = 'folderCardCategories';
        catContainer.style.cssText = 'max-height:300px; overflow-y:auto; border:1px solid rgba(128,128,128,0.15); border-radius:4px; padding:0.5em;';

        if ((categories && categories.length > 0) || checkedIdsStr) {
            renderFolderCardCategories(catContainer, categories || [], checkedIdsStr);
        } else if (categories !== null && categories !== undefined) {
            catContainer.innerHTML = '<div style="opacity:0.5; padding:0.5em;">No categories available from server. Click Refresh Categories to try again.</div>';
        } else {
            catContainer.innerHTML = '<div style="opacity:0.5; padding:0.5em;">Loading categories...</div>';
        }

        card.appendChild(catContainer);
        list.appendChild(card);
        updateMultiFolderEmptyHints(view);
        updateLibrarySourcePanels(view);
    }

    function renderFolderCardCategories(container, categories, checkedIdsStr) {
        var checkedIds = [];
        if (checkedIdsStr) {
            var parts = checkedIdsStr.split(',');
            for (var i = 0; i < parts.length; i++) {
                var n = parseInt(parts[i].trim(), 10);
                if (!isNaN(n)) checkedIds.push(n);
            }
        }

        categories = withRememberedCategories(categories, checkedIds);
        var html = categories.length ? '' : '<div style="opacity:0.65;">Click Refresh Categories to load the category list.</div>';
        for (var i = 0; i < categories.length; i++) {
            var cat = categories[i];
            var checked = checkedIds.indexOf(cat.CategoryId) >= 0 ? ' checked' : '';
            html += '<div class="checkboxContainer" style="margin:0.3em 0; padding:0.2em 0.5em;">';
            html += '<label style="display:flex; align-items:center; cursor:pointer;">';
            html += '<input type="checkbox" class="folderCategoryCheckbox" data-category-id="' + cat.CategoryId + '"' + checked + ' style="margin-right:0.5em;" />';
            html += '<span>' + escapeHtml(cat.CategoryName) + ' <span style="opacity:0.5;">(ID: ' + cat.CategoryId + ')</span></span>';
            html += '</label>';
            html += '</div>';
        }
        container.innerHTML = html;
    }

    function clearFolderCardCategories(view, type) {
        populateFolderCheckboxes(view, type, []);
    }

    function populateFolderCheckboxes(view, type, categories) {
        var ui = folderUi(type);
        var cards = view.querySelectorAll(ui.list + ' .folderCard');
        for (var i = 0; i < cards.length; i++) {
            var card = cards[i];
            var checkedIdsStr = getFolderCardCategoryIds(card).join(',');
            card.setAttribute('data-checked-ids', checkedIdsStr);
            var catContainer = card.querySelector('.folderCardCategories');
            renderFolderCardCategories(catContainer, categories, checkedIdsStr);
        }
    }

    function loadFolderEntries(view, type, mappingsText, categories) {
        var ui = folderUi(type);
        view.querySelector(ui.list).innerHTML = '';

        if (!mappingsText) return;

        var lines = mappingsText.split('\n');
        for (var i = 0; i < lines.length; i++) {
            var line = lines[i].trim();
            if (!line) continue;
            var eqIdx = line.indexOf('=');
            if (eqIdx < 0) continue;
            var name = line.substring(0, eqIdx).trim();
            var ids = line.substring(eqIdx + 1).trim();
            addFolderEntry(view, type, name, ids, categories);
        }
    }

    function getFolderCardCategoryIds(card) {
        var stored = (card.getAttribute('data-checked-ids') || '').split(',').map(Number)
            .filter(function (id) { return Number.isInteger(id) && id > 0; });
        return selectedCategoryIds(card.querySelectorAll('.folderCategoryCheckbox'), stored);
    }

    function readFolderMappings(view, type) {
        var ui = folderUi(type);
        return Array.from(view.querySelectorAll(ui.list + ' .folderCard')).map(function (card) {
            return { name: card.querySelector('.folderCardName').value.trim(), ids: getFolderCardCategoryIds(card) };
        }).filter(function (entry) { return entry.name && entry.ids.length; });
    }

    function serializeFolderEntries(view, type) {
        return readFolderMappings(view, type).map(function (entry) { return entry.name + '=' + entry.ids.join(','); }).join('\n');
    }

    function connectionTestPayload(view) {
        return {
            BaseUrl: view.querySelector('.txtBaseUrl').value.trim().replace(/\/+$/, ''),
            Username: view.querySelector('.txtUsername').value,
            Password: view.querySelector('.txtPassword').value,
            HttpUserAgent: view.querySelector('.txtHttpUserAgent').value.trim()
        };
    }

    function testXtreamConnection(instance) {
        var view = instance.view;
        var resultEl = view.querySelector('.connectionTestResult');
        resultEl.innerHTML = '<span style="opacity:0.5;">Testing connection...</span>';

        var payload = connectionTestPayload(view);

        if (!payload.BaseUrl || !payload.Username || !payload.Password) {
            setPillResult(resultEl, false, 'Please enter server URL, username, and password.');
            return;
        }

        // Route through the Emby server endpoint so credentials never appear in the
        // browser Network tab as a direct request to the provider.
        ApiClient.ajax({
            url: ApiClient.getUrl('XC2EMBY/TestConnection'),
            type: 'POST',
            contentType: 'application/json',
            dataType: 'json',
            data: JSON.stringify(payload)
        }).then(function (result) {
            if (result.Success && result.MaxConnections > 0) {
                // Keep headroom above the provider-reported connection count. Emby's live-TV
                // lifecycle can briefly overlap the old and new tuner while changing channels,
                // so matching the provider count exactly can reject an otherwise valid tune.
                var tunerCapacity = Math.min(
                    2147483647,
                    result.MaxConnections * 2);
                view.querySelector('.txtTunerCount').value = tunerCapacity;
                setPillResult(resultEl, true,
                    result.Message + ' · XC2EMBY tuner capacity ' + tunerCapacity);
            } else {
                setPillResult(resultEl, result.Success, result.Message);
            }
        }).catch(function () {
            setPillResult(resultEl, false, 'Connection test request failed. Check the Emby server logs.');
        });
    }

    // ---- Folder browser ----

    function openBrowser(view, targetFieldSel) {
        var modal = view.querySelector('.strmBrowserModal');
        modal.setAttribute('data-target-field', targetFieldSel || '.txtStrmLibraryPath');
        modal.style.display = 'flex';
        // Always start navigation at the STRM library root regardless of which field triggered
        var startPath = (view.querySelector('.txtStrmLibraryPath').value || '').trim() || null;
        browserNavigate(view, startPath);
    }

    function closeBrowser(view) {
        view.querySelector('.strmBrowserModal').style.display = 'none';
    }

    function browserNavigate(view, path) {
        var modal = view.querySelector('.strmBrowserModal');
        var listEl = modal.querySelector('.browserList');
        listEl.innerHTML = '<div style="padding:1.2em 1.5em; opacity:0.5;">Loading...</div>';
        modal.querySelector('.txtBrowserCurrentPath').value = path || '';

        var url = ApiClient.getUrl('XC2EMBY/BrowsePath');
        if (path) url += '?path=' + encodeURIComponent(path);

        ApiClient.ajax({ type: 'GET', url: url, dataType: 'json' })
            .then(function (result) { browserRenderList(view, result); })
            .catch(function () {
                listEl.innerHTML = '<div style="padding:1.2em 1.5em; color:#cc0000;">Failed to load directory.</div>';
            });
    }

    function browserRenderList(view, result) {
        var modal = view.querySelector('.strmBrowserModal');
        var listEl = modal.querySelector('.browserList');
        listEl.innerHTML = '';

        modal.querySelector('.txtBrowserCurrentPath').value = result.CurrentPath || '';

        var isRoot = !result.CurrentPath;

        if (!isRoot) {
            var upRow = createBrowserRow('', '../  Parent directory', function () {
                browserNavigate(view, result.ParentPath || null);
            });
            listEl.appendChild(upRow);
        }

        if (result.Directories && result.Directories.length > 0) {
            result.Directories.forEach(function (dir) {
                var parts = dir.replace(/\\/g, '/').split('/').filter(function (p) { return p.length > 0; });
                var name = parts.length > 0 ? parts[parts.length - 1] : dir;
                var row = createBrowserRow('\u2192', name, function () {
                    browserNavigate(view, dir);
                });
                listEl.appendChild(row);
            });
        } else if (isRoot) {
            listEl.innerHTML = '<div style="padding:1.2em 1.5em; opacity:0.5;">No accessible folders found.</div>';
        } else {
            var emptyEl = document.createElement('div');
            emptyEl.style.cssText = 'padding:1.2em 1.5em; opacity:0.5;';
            emptyEl.textContent = 'No subdirectories.';
            listEl.appendChild(emptyEl);
        }
    }

    function createBrowserRow(icon, label, onClick) {
        var row = document.createElement('div');
        row.className = 'browserRow';
        row.style.cssText = 'display:flex; align-items:center; gap:0.8em; padding:0.6em 1.5em; cursor:pointer; border-bottom:1px solid rgba(128,128,128,0.07); user-select:none;';
        var iconEl = document.createElement('span');
        iconEl.textContent = icon;
        iconEl.style.cssText = 'flex-shrink:0; width:1.2em; text-align:center; opacity:0.6;';
        var labelEl = document.createElement('span');
        labelEl.textContent = label;
        labelEl.style.cssText = 'font-size:0.9em; font-family:monospace;';
        row.appendChild(iconEl);
        row.appendChild(labelEl);
        row.addEventListener('click', onClick);
        return row;
    }

    function validateStrmPath(view) {
        var path = (view.querySelector('.txtStrmLibraryPath').value || '').trim();
        var resultEl = view.querySelector('.strmPathValidationResult');
        if (!path) {
            resultEl.innerHTML = '';
            return;
        }
        resultEl.innerHTML = '<span style="opacity:0.5;">Checking STRM root...</span>';
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/ValidateStrmPath'),
            contentType: 'application/json',
            data: JSON.stringify({ Path: path }),
            dataType: 'json'
        }).then(function (result) {
            setPillResult(resultEl, result.Success, result.Success ? 'STRM root is writable.' : result.Message);
        }).catch(function () {
            setPillResult(resultEl, false, 'Validation request failed.');
        });
    }

    // ---- Cached category loading (instant from config) ----

    function loadCachedCategories(instance, config) {
        var view = instance.view;
        instance.categoryRequests = {};
        instance.refreshedVodCategories = null;
        instance.refreshedSeriesCategories = null;
        ['vod', 'documentary', 'series', 'docuSeries'].forEach(function (type) {
            var ui = libraryCategoryUi(type);
            instance[ui.loaded] = [];
            view.querySelectorAll(ui.refresh).forEach(function (button) { button.disabled = false; });
            view.querySelectorAll(ui.status).forEach(function (el) { el.textContent = ''; });
            renderCategoryList(view, ui.list, [], ui.checkbox, instance[ui.selected]);
            setCategoryBulkButtons(view, type);
            updateCategoryCountBadge(view, type);
        });

        // VOD categories
        var vodLoaded = false;
        if (config.CachedVodCategories) {
            try {
                var vodCats = JSON.parse(config.CachedVodCategories);
                if (vodCats && vodCats.length > 0) {
                    vodLoaded = true;
                    instance.loadedVodCategories = vodCats;
                    renderCategoryList(view, '.vodCategoriesList', vodCats, 'vodCategoryCheckbox', instance.selectedVodCategoryIds);
                    view.querySelector('.btnSelectAllVodCategories').disabled = false;
                    view.querySelector('.btnDeselectAllVodCategories').disabled = false;
                    var statusEl = view.querySelector('.vodCategoriesStatus');
                    if (statusEl) statusEl.textContent = '';
                    updateCategoryCountBadge(view, 'vod');

                    populateFolderCheckboxes(view, 'movie', vodCats);
                    instance.loadedDocumentaryCategories = vodCats;
                    renderCategoryList(view, '.documentaryCategoriesList', vodCats, 'documentaryCategoryCheckbox', instance.selectedDocumentaryCategoryIds);
                    view.querySelector('.btnSelectAllDocumentaryCategories').disabled = false;
                    view.querySelector('.btnDeselectAllDocumentaryCategories').disabled = false;
                    var docStatusEl = view.querySelector('.documentaryCategoriesStatus');
                    if (docStatusEl) docStatusEl.textContent = '';
                    updateCategoryCountBadge(view, 'documentary');
                    populateFolderCheckboxes(view, 'documentary', vodCats);
                    crossDisableVodCategories(view);
                }
            } catch (e) { /* ignore parse errors */ }
        }
        if (!vodLoaded) {
            clearFolderCardCategories(view, 'movie');
            clearFolderCardCategories(view, 'documentary');
            var vodListEl = view.querySelector('.vodCategoriesList');
            if (vodListEl && !vodListEl.innerHTML.trim()) {
                vodListEl.innerHTML = '<div style="opacity:0.5;">Click "Refresh Categories" to load.</div>';
            }
            var docListEl = view.querySelector('.documentaryCategoriesList');
            if (docListEl && !docListEl.innerHTML.trim()) {
                docListEl.innerHTML = '<div style="opacity:0.5;">Click "Refresh Categories" to load.</div>';
            }
        }

        // Series categories
        var seriesLoaded = false;
        if (config.CachedSeriesCategories) {
            try {
                var seriesCats = JSON.parse(config.CachedSeriesCategories);
                if (seriesCats && seriesCats.length > 0) {
                    seriesLoaded = true;
                    instance.loadedSeriesCategories = seriesCats;
                    renderCategoryList(view, '.seriesCategoriesList', seriesCats, 'seriesCategoryCheckbox', instance.selectedSeriesCategoryIds);
                    view.querySelector('.btnSelectAllSeriesCategories').disabled = false;
                    view.querySelector('.btnDeselectAllSeriesCategories').disabled = false;
                    var statusEl = view.querySelector('.seriesCategoriesStatus');
                    if (statusEl) statusEl.textContent = '';
                    updateCategoryCountBadge(view, 'series');

                    populateFolderCheckboxes(view, 'series', seriesCats);
                    instance.loadedDocuSeriesCategories = seriesCats;
                    renderCategoryList(view, '.docuSeriesCategoriesList', seriesCats, 'docuSeriesCategoryCheckbox', instance.selectedDocuSeriesCategoryIds);
                    view.querySelector('.btnSelectAllDocuSeriesCategories').disabled = false;
                    view.querySelector('.btnDeselectAllDocuSeriesCategories').disabled = false;
                    var docuStatusEl = view.querySelector('.docuSeriesCategoriesStatus');
                    if (docuStatusEl) docuStatusEl.textContent = '';
                    updateCategoryCountBadge(view, 'docuSeries');
                    populateFolderCheckboxes(view, 'docuSeries', seriesCats);
                    crossDisableSeriesCategories(view);
                }
            } catch (e) { /* ignore parse errors */ }
        }
        if (!seriesLoaded) {
            clearFolderCardCategories(view, 'series');
            clearFolderCardCategories(view, 'docuSeries');
            var seriesListEl = view.querySelector('.seriesCategoriesList');
            if (seriesListEl && !seriesListEl.innerHTML.trim()) {
                seriesListEl.innerHTML = '<div style="opacity:0.5;">Click "Refresh Categories" to load.</div>';
            }
            var docuListEl = view.querySelector('.docuSeriesCategoriesList');
            if (docuListEl && !docuListEl.innerHTML.trim()) {
                docuListEl.innerHTML = '<div style="opacity:0.5;">Click "Refresh Categories" to load.</div>';
            }
        }

        crossDisableVodCategories(view);
        crossDisableSeriesCategories(view);
        updateLibrarySourcePanels(view);

        // Do not leave stale checkboxes from a previous settings load.
        instance.loadedCategories = [];
        view.querySelector('.categoriesList').innerHTML = '';
        view.querySelector('.liveCategoryLoadResult').textContent = '';
        if (config.CachedLiveCategories) {
            try {
                var liveCats = JSON.parse(config.CachedLiveCategories);
                if (liveCats && liveCats.length > 0) {
                    instance.loadedCategories = liveCats;
                    renderCategoryList(view, '.categoriesList', liveCats, 'categoryCheckbox', instance.selectedCategoryIds);
                }
            } catch (e) { /* ignore parse errors */ }
        }
        instance.liveOrphanedCategories = config.OrphanedLiveCategories;
        updateLiveCategoryEditor(instance);
    }

    // Flags selected Live TV categories that vanished from the provider's category
    // list on the last refresh (the provider renumbered the category's ID while
    // keeping its name) and, when a same-named category exists under a new ID,
    // offers a one-click fix.
    function renderOrphanedLiveCategories(view, instance, orphanedJson) {
        var banner = view.querySelector('.orphanedCategoriesBanner');
        if (!banner) return;

        var orphaned = [];
        if (orphanedJson) {
            try { orphaned = JSON.parse(orphanedJson) || []; } catch (e) { orphaned = []; }
        }
        var available = (instance.loadedCategories || []).map(function (category) { return category.CategoryId; });
        orphaned = Array.isArray(orphaned) ? orphaned.filter(function (entry) {
            return entry && instance.selectedCategoryIds.indexOf(entry.OldId) >= 0 && available.indexOf(entry.OldId) < 0;
        }) : [];

        if (!orphaned.length) {
            banner.style.display = 'none';
            banner.innerHTML = '';
            return;
        }

        var html = '<div style="font-weight:600; margin-bottom:0.4em;">&#9888; ' + orphaned.length +
            ' selected categor' + (orphaned.length === 1 ? 'y' : 'ies') + ' no longer exist' + (orphaned.length === 1 ? 's' : '') +
            ' in the current provider list. Selections are remembered if the same IDs return:</div>';

        for (var i = 0; i < orphaned.length; i++) {
            var o = orphaned[i];
            html += '<div class="orphanRow" style="display:flex; align-items:center; gap:0.5em; margin:0.3em 0; flex-wrap:wrap;">';
            html += '<span>"' + escapeHtml(o.Name) + '" (id ' + o.OldId + ') is unavailable.</span>';
            if (o.SuggestedId) {
                html += '<button type="button" class="raised button-secondary btnApplyOrphanFix" ' +
                    'data-old-id="' + o.OldId + '" data-new-id="' + o.SuggestedId + '" style="padding:0.2em 0.7em; font-size:0.85em;">' +
                    'Use "' + escapeHtml(o.SuggestedName) + '" (id ' + o.SuggestedId + ') instead</button>';
            } else {
                html += '<span style="opacity:0.7; font-style:italic;">No matching category found by name &mdash; pick a replacement manually below.</span>';
            }
            html += '</div>';
        }
        html += '<div style="opacity:0.7; font-size:0.85em; margin-top:0.3em;">Click "Use ... instead", then Save to apply.</div>';

        banner.innerHTML = html;
        banner.style.display = 'block';

        var fixButtons = banner.querySelectorAll('.btnApplyOrphanFix');
        for (var j = 0; j < fixButtons.length; j++) {
            fixButtons[j].addEventListener('click', function (e) {
                var btn = e.currentTarget;
                var oldId = parseInt(btn.getAttribute('data-old-id'), 10);
                var newId = parseInt(btn.getAttribute('data-new-id'), 10);

                instance.selectedCategoryIds = (instance.selectedCategoryIds || []).filter(function (id) { return id !== oldId; });
                if (instance.selectedCategoryIds.indexOf(newId) === -1) {
                    instance.selectedCategoryIds.push(newId);
                }

                var newBox = view.querySelector('.categoryCheckbox[data-category-id="' + newId + '"]');
                if (newBox) newBox.checked = true;

                updateLiveCategoryEditor(instance);
            });
        }
    }

    function renderCategoryList(view, listSelector, categories, checkboxClass, selectedIds) {
        var listEl = view.querySelector(listSelector);
        if (!listEl) return;
        if (checkboxClass !== 'categoryCheckbox') categories = withRememberedCategories(categories, selectedIds);
        var html = '';
        for (var i = 0; i < categories.length; i++) {
            var cat = categories[i];
            var checked = selectedIds.indexOf(cat.CategoryId) >= 0 ? ' checked' : '';
            html += '<div class="checkboxContainer" style="margin:0.15em 0;">';
            html += '<label style="display:flex; align-items:center; cursor:pointer;">';
            html += '<input type="checkbox" class="' + checkboxClass + '" data-category-id="' + cat.CategoryId + '"' + checked + ' style="margin-right:0.5em;" />';
            html += '<span>' + escapeHtml(cat.CategoryName) + '</span>';
            html += '</label>';
            html += '</div>';
        }
        listEl.innerHTML = html;
    }

    function withRememberedCategories(categories, selectedIds) {
        var known = new Set();
        var result = [];
        categories.forEach(function (category) {
            var id = Number(category.CategoryId);
            if (!Number.isInteger(id) || id <= 0 || known.has(id)) return;
            known.add(id);
            result.push({ CategoryId: id, CategoryName: category.CategoryName || 'Category ' + id });
        });
        (selectedIds || []).forEach(function (value) {
            var id = Number(value);
            if (!Number.isInteger(id) || id <= 0 || known.has(id)) return;
            known.add(id);
            result.push({ CategoryId: id, CategoryName: 'Currently unavailable (ID ' + id + ')' });
        });
        return result;
    }

    // Disable checkboxes in dstClass whose IDs are already checked in srcClass.
    // Re-enables any that are no longer checked in src.
    function crossDisableCategories(view, srcClass, dstClass) {
        var srcChecked = {};
        var srcBoxes = view.querySelectorAll('.' + srcClass);
        for (var i = 0; i < srcBoxes.length; i++) {
            if (srcBoxes[i].checked) {
                srcChecked[srcBoxes[i].getAttribute('data-category-id')] = true;
            }
        }
        var dstBoxes = view.querySelectorAll('.' + dstClass);
        for (var j = 0; j < dstBoxes.length; j++) {
            var id = dstBoxes[j].getAttribute('data-category-id');
            var shouldDisable = !!srcChecked[id] && !dstBoxes[j].checked;
            dstBoxes[j].disabled = shouldDisable;
            var label = dstBoxes[j].parentNode;
            if (label) {
                label.style.opacity = shouldDisable ? '0.4' : '';
                label.style.cursor = shouldDisable ? 'not-allowed' : '';
                label.title = shouldDisable ? 'Already selected in the other section' : '';
            }
        }
    }

    function crossDisableVodCategories(view) {
        if (view.querySelector('.chkEnableGenreBasedLibraryRouting').checked ||
            view.querySelector('.selMovieSourceMode').value === 'all' ||
            view.querySelector('.selDocumentarySourceMode').value === 'all') {
            clearCategoryDisables(view, 'vodCategoryCheckbox');
            clearCategoryDisables(view, 'documentaryCategoryCheckbox');
            return;
        }
        crossDisableCategories(view, 'vodCategoryCheckbox', 'documentaryCategoryCheckbox');
        crossDisableCategories(view, 'documentaryCategoryCheckbox', 'vodCategoryCheckbox');
    }

    function crossDisableSeriesCategories(view) {
        if (view.querySelector('.chkEnableGenreBasedLibraryRouting').checked) {
            clearCategoryDisables(view, 'seriesCategoryCheckbox');
            clearCategoryDisables(view, 'docuSeriesCategoryCheckbox');
            return;
        }
        crossDisableCategories(view, 'seriesCategoryCheckbox', 'docuSeriesCategoryCheckbox');
        crossDisableCategories(view, 'docuSeriesCategoryCheckbox', 'seriesCategoryCheckbox');
    }

    function clearCategoryDisables(view, checkboxClass) {
        var boxes = view.querySelectorAll('.' + checkboxClass);
        for (var i = 0; i < boxes.length; i++) {
            boxes[i].disabled = false;
            var label = boxes[i].parentNode;
            if (label) {
                label.style.opacity = '';
                label.style.cursor = '';
                label.title = '';
            }
        }
    }

    function updateGenreRoutingNotices(view) {
        updateLibrarySourcePanels(view);
    }

    function resolveVodCategoryMode(mode, ids) {
        return mode === 'all' || mode === 'selected' ? mode : ((ids || []).length ? 'selected' : 'all');
    }

    function updateLibrarySourcePanels(view) {
        var routeByGenre = view.querySelector('.chkEnableGenreBasedLibraryRouting').checked;
        var scopes = {};
        var panels = {
            vod: ['Movies', '.selMovieSourceMode'],
            documentary: ['Documentaries', '.selDocumentarySourceMode', 'Movies'],
            series: ['Series'],
            docuSeries: ['DocuSeries', null, 'TV Shows']
        };
        Object.keys(panels).forEach(function (type) {
            var panel = view.querySelector('.tab' + panels[type][0]);
            var summary = panel && panel.querySelector('.librarySourceSummary');
            if (!summary) return;
            var ui = libraryCategoryUi(type);
            var folder = folderUi(ui.folder);
            var multi = view.querySelector(folder.select).value === 'custom';
            var inherited = routeByGenre && panels[type][2];
            var modeSelector = panels[type][1];
            var all = !multi && modeSelector && view.querySelector(modeSelector).value === 'all';
            var selected = view.querySelectorAll('.' + ui.checkbox + ':checked').length;
            var flat = view.querySelector(folder.single);
            flat.style.display = multi || inherited ? 'none' : '';
            flat.querySelector('.libraryFlatCategories').style.display = all ? 'none' : '';
            var mappings = multi ? readFolderMappings(view, ui.folder) : [];
            var mapped = new Set();
            var duplicate = new Set();
            mappings.forEach(function (entry) {
                entry.ids.forEach(function (id) {
                    if (mapped.has(id)) duplicate.add(id);
                    mapped.add(id);
                });
            });
            scopes[type] = all ? 'All provider categories are included.' :
                (multi ? mapped.size : selected) === 0 ? 'No source categories selected. Sync is skipped.' :
                    multi ? mapped.size + ' categories assigned to output folders.' :
                    selected + ' selected ' + (selected === 1 ? 'category.' : 'categories.');
            if (inherited) {
                var parent = type === 'documentary' ? 'vod' : 'series';
                summary.textContent = 'Inherited from ' + inherited + ': ' + scopes[parent] +
                    (multi ? (mappings.length ? ' The folder assignments below still apply to this library.' :
                        ' Assign categories to output folders below before syncing.') : '');
            } else {
                summary.textContent = scopes[type];
            }
            panel.querySelector('.libraryMappingWarning').textContent = duplicate.size
                ? duplicate.size + (duplicate.size === 1 ? ' category maps' : ' categories map') +
                    ' to more than one folder. The last assignment wins.' : '';
        });
    }

    // ---- Live TV Categories ----

    function getLiveCategoryMode(config) {
        var mode = String(config.LiveCategoryMode || '').toLowerCase();
        if (mode === 'all' || mode === 'selected') return mode;
        return (config.SelectedLiveCategoryIds || []).length ? 'selected' : 'all';
    }

    function applyLiveCategoryFilters(view) {
        var search = view.querySelector('.liveCategorySearch').value.trim().toLowerCase();
        var excludedOnly = view.querySelector('.chkShowExcludedLiveCategories').checked;
        var boxes = view.querySelectorAll('.categoryCheckbox');
        for (var i = 0; i < boxes.length; i++) {
            var row = boxes[i].closest('.checkboxContainer');
            row.style.display = (!excludedOnly || !boxes[i].checked) &&
                row.textContent.toLowerCase().indexOf(search) >= 0 ? '' : 'none';
        }
    }

    function updateLiveCategoryEditor(instance) {
        var view = instance.view;
        var selectedMode = view.querySelector('.selLiveCategoryMode').value === 'selected';
        view.querySelector('.liveCategoryEditor').style.display = selectedMode ? '' : 'none';
        var summary = view.querySelector('.liveCategorySelectionSummary');
        if (!selectedMode) {
            summary.textContent = 'All available categories are included. Your saved selection is kept for when you switch back.';
            return;
        }

        var available = instance.loadedCategories.length;
        var retained = instance.selectedCategoryIds.length;
        if (!retained) {
            summary.textContent = 'No categories selected. Saving this selection exposes no channels.';
        } else if (!available) {
            summary.textContent = 'Your selected categories are saved. Refresh Categories to see which are currently available.';
        } else {
            var visibleSelected = view.querySelectorAll('.categoryCheckbox:checked').length;
            var unavailable = Math.max(0, retained - visibleSelected);
            summary.textContent = visibleSelected + ' of ' + available + ' available categories selected.' +
                (unavailable ? ' ' + unavailable + ' unavailable selection(s) remembered.' : '') +
                (!visibleSelected ? ' Other categories will stay excluded.' : '');
        }
        view.querySelector('.btnLoadCategories').disabled = !!instance.isLoadingLiveCategories;
        view.querySelector('.btnSelectAllCategories').disabled = available === 0;
        view.querySelector('.btnDeselectAllCategories').disabled = retained === 0;
        applyLiveCategoryFilters(view);
        renderOrphanedLiveCategories(view, instance, instance.liveOrphanedCategories);
    }

    function loadCategories(instance) {
        if (instance.isLoadingLiveCategories) return;
        var view = instance.view;
        var loadingEl = view.querySelector('.categoriesLoading');
        var resultEl = view.querySelector('.liveCategoryLoadResult');
        instance.isLoadingLiveCategories = true;
        loadingEl.style.display = 'block';
        resultEl.textContent = '';
        updateLiveCategoryEditor(instance);

        ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/Categories/Live')).then(function (categories) {
            if (!Array.isArray(categories) || categories.length === 0) {
                resultEl.textContent = 'No categories returned. Existing selections were kept.';
                return;
            }
            instance.loadedCategories = categories;
            renderCategoryList(view, '.categoriesList', categories, 'categoryCheckbox', instance.selectedCategoryIds);
            // The refresh recomputed suggestions; do not overwrite unsaved selections.
            return ApiClient.getPluginConfiguration(pluginId).then(function (freshConfig) {
                instance.liveOrphanedCategories = freshConfig.OrphanedLiveCategories;
            }).catch(function () { /* non-critical */ });
        }).catch(function () {
            resultEl.textContent = 'Could not load categories. Existing selections were kept.';
        }).then(function () {
            instance.isLoadingLiveCategories = false;
            loadingEl.style.display = 'none';
            updateLiveCategoryEditor(instance);
        });
    }

    function toggleAllCategories(view, checked) {
        var checkboxes = view.querySelectorAll('.categoryCheckbox');
        for (var i = 0; i < checkboxes.length; i++) {
            checkboxes[i].checked = checked;
        }
    }

    function getSelectedCategoryIds(instance) {
        var view = instance.view;
        var checkboxes = view.querySelectorAll('.categoryCheckbox');
        var ids = [];
        var visibleIds = {};
        for (var i = 0; i < checkboxes.length; i++) {
            var id = parseInt(checkboxes[i].getAttribute('data-category-id'), 10);
            if (isNaN(id)) continue;
            visibleIds[id] = true;
            if (checkboxes[i].checked) {
                ids.push(id);
            }
        }
        if (checkboxes.length === 0) {
            return instance.selectedCategoryIds;
        }

        // The provider can temporarily remove a Live TV category and restore it hours
        // or days later with the same ID. It has no checkbox while absent, so preserve
        // its previous selected state instead of silently dropping it on Save. Visible
        // unchecked categories are deliberately not preserved, which keeps intentional
        // exclusions (for example a backup category) disabled.
        var rememberedIds = instance.selectedCategoryIds || [];
        for (var j = 0; j < rememberedIds.length; j++) {
            var rememberedId = parseInt(rememberedIds[j], 10);
            if (!isNaN(rememberedId) && !visibleIds[rememberedId] && ids.indexOf(rememberedId) === -1) {
                ids.push(rememberedId);
            }
        }
        return ids;
    }

    // The pair shares one provider catalog. A refresh updates only the page;
    // settings and their task triggers are changed only by Save.
    function refreshLibraryCategories(instance, kind) {
        var requests = instance.categoryRequests || (instance.categoryRequests = {});
        if (requests[kind]) return requests[kind];
        var view = instance.view;
        var sources = kind === 'Vod' ? ['vod', 'documentary'] : ['series', 'docuSeries'];
        var active = sources.map(libraryCategoryUi);
        function setStatus(message, refreshing) {
            active.forEach(function (ui) {
                view.querySelectorAll(ui.status).forEach(function (el) { el.textContent = message; });
                view.querySelectorAll(ui.refresh).forEach(function (el) { el.disabled = refreshing; });
            });
        }
        setStatus('Fetching categories…', true);
        requests[kind] = ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/Categories/' + kind, { FetchOnly: true }))
            .then(function (categories) {
                if (requests !== instance.categoryRequests) return;
                if (!Array.isArray(categories) || !categories.length) {
                    setStatus('No categories returned. Selections were kept.', false);
                    return;
                }
                instance['refreshed' + kind + 'Categories'] = categories;
                sources.forEach(function (type) {
                    var ui = libraryCategoryUi(type);
                    var previous = selectedCategoryIds(view.querySelectorAll('.' + ui.checkbox), instance[ui.selected]);
                    instance[ui.loaded] = categories;
                    renderCategoryList(view, ui.list, categories, ui.checkbox, previous);
                    setCategoryBulkButtons(view, type);
                    populateFolderCheckboxes(view, ui.folder, categories);
                    updateCategoryCountBadge(view, type);
                    var search = view.querySelector('.' + type + 'CategorySearch');
                    if (search) filterCategoryList(view, ui.list, search.value);
                });
                if (kind === 'Vod') crossDisableVodCategories(view);
                else crossDisableSeriesCategories(view);
                updateLibrarySourcePanels(view);
                setStatus('Loaded ' + categories.length + ' from saved provider settings.', false);
            }).catch(function () {
                if (requests === instance.categoryRequests)
                    setStatus('Couldn’t load categories. Check saved provider settings. Selections were kept.', false);
            }).then(function () {
                delete requests[kind];
            });
        return requests[kind];
    }

    function libraryCategoryUi(type) {
        var suffix = { vod: 'Vod', documentary: 'Documentary', series: 'Series', docuSeries: 'DocuSeries' }[type];
        var prefix = '.' + type + 'Categories';
        return {
            kind: type === 'vod' || type === 'documentary' ? 'Vod' : 'Series',
            folder: type === 'vod' ? 'movie' : type,
            checkbox: type + 'CategoryCheckbox', list: prefix + 'List',
            loaded: 'loaded' + suffix + 'Categories', selected: 'selected' + suffix + 'CategoryIds',
            selectAll: '.btnSelectAll' + suffix + 'Categories', deselectAll: '.btnDeselectAll' + suffix + 'Categories',
            status: prefix + 'Status, ' + prefix + 'MultiStatus',
            refresh: '.btnLoad' + suffix + 'Categories, .btnLoad' + suffix + 'CategoriesMulti'
        };
    }

    function selectedCategoryIds(boxes, fallback) {
        if (!boxes.length) return fallback || [];
        return Array.from(boxes).filter(function (box) { return box.checked; })
            .map(function (box) { return Number(box.getAttribute('data-category-id')); });
    }

    function sourceCategoryIds(instance, type) {
        var view = instance.view;
        var ui = libraryCategoryUi(type);
        var folder = folderUi(ui.folder);
        if (view.querySelector(folder.select).value === 'custom') {
            return Array.from(new Set(readFolderMappings(view, ui.folder).flatMap(function (entry) { return entry.ids; })));
        }
        return selectedCategoryIds(view.querySelectorAll('.' + ui.checkbox), instance[ui.selected]);
    }

    function setCategoryBulkButtons(view, type) {
        var ui = libraryCategoryUi(type);
        var any = view.querySelectorAll('.' + ui.checkbox).length > 0;
        view.querySelector(ui.selectAll).disabled = !any;
        view.querySelector(ui.deselectAll).disabled = !any;
    }

    function toggleLibraryCategories(view, type, checked) {
        var ui = libraryCategoryUi(type);
        view.querySelectorAll('.' + ui.checkbox).forEach(function (box) {
            // Select All must not select a category assigned to the paired library.
            if (!checked || !box.disabled) box.checked = checked;
        });
        updateCategoryCountBadge(view, type);
        if (ui.kind === 'Vod') crossDisableVodCategories(view);
        else crossDisableSeriesCategories(view);
        updateLibrarySourcePanels(view);
    }

    // ---- Sync operations ----

    function getSyncProgressDisplay(progress) {
        var preparing = !!progress.IsPreparing;
        var total = (preparing ? progress.PreparationTotal : progress.Total) || 0;
        var completed = (preparing ? progress.Prepared : progress.Completed) || 0;
        var pct = total > 0 ? Math.max(0, Math.min(100, Math.round((completed / total) * 100))) : 0;
        return {
            percent: pct,
            detail: preparing
                ? completed + ' / ' + total + ' prepared (' + (progress.Failed || 0) + ' failed) \u2014 ' + pct + '%'
                : completed + ' / ' + total + ' (' + (progress.Skipped || 0) + ' skipped, ' + (progress.Failed || 0) + ' failed) \u2014 ' + pct + '%'
        };
    }

    function renderProgressBar(resultEl, progress) {
        var display = getSyncProgressDisplay(progress);
        var phase = progress.Phase || 'Working';
        var pct = display.percent;

        resultEl.innerHTML =
            '<div style="margin:0.5em 0;">' +
                '<div style="background:rgba(128,128,128,0.2); border-radius:4px; height:20px; overflow:hidden;">' +
                    '<div style="background:' + accentColor + '; height:100%; width:' + pct + '%; transition:width 0.3s ease; border-radius:4px;"></div>' +
                '</div>' +
                '<div style="opacity:0.7; margin-top:0.4em; font-size:0.9em;">' +
                    escapeHtml(phase) + ' \u2014 ' + escapeHtml(display.detail) +
                '</div>' +
            '</div>';
    }

    function renderSyncResult(resultEl, result) {
        var total = result.Total || 0;
        var completed = typeof result.Completed === 'number' ? result.Completed : total;
        var progress = {
            Phase: result.Message || 'Complete',
            Total: total,
            Completed: completed,
            Skipped: result.Skipped || 0,
            Failed: result.Failed || 0
        };
        renderProgressBar(resultEl, progress);

        var cls = result.Success ? 'success' : 'error';
        var icon = result.Success ? '\u2713' : '\u2717';
        var msg = result.Success
            ? result.Message + ' (Total: ' + total + ', Skipped: ' + (result.Skipped || 0) + ', Failed: ' + (result.Failed || 0) + ')'
            : result.Message;
        resultEl.innerHTML += '<span class="result-pill ' + cls + '">' + icon + '  ' + escapeHtml(msg) + '</span>';
    }

    function fetchAndRenderSyncProgress(view, type) {
        var resultMap = {
            Movies: '.syncMoviesResult',
            Documentaries: '.syncDocumentariesResult',
            Series: '.syncSeriesResult',
            DocuSeries: '.syncDocuSeriesResult'
        };
        var resultEl = view.querySelector(resultMap[type]);
        return ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/Sync/Status')).then(function (status) {
            var progress = status[type];
            if (!progress) return;
            if (progress.IsRunning || progress.Total > 0) {
                renderProgressBar(resultEl, progress);
            }
        });
    }

    function pollSyncProgress(view, type) {
        var resultMap = {
            Movies: '.syncMoviesResult',
            Documentaries: '.syncDocumentariesResult',
            Series: '.syncSeriesResult',
            DocuSeries: '.syncDocuSeriesResult'
        };
        var resultClass = resultMap[type];
        var resultEl = view.querySelector(resultClass);
        renderProgressBar(resultEl, { Phase: 'Starting sync', Total: 0, Completed: 0, Skipped: 0, Failed: 0 });

        fetchAndRenderSyncProgress(view, type).catch(function () { });

        var intervalId = setInterval(function () {
            fetchAndRenderSyncProgress(view, type).catch(function () {
                // Ignore poll errors; the POST completion will handle cleanup
            });
        }, 1000);

        return intervalId;
    }

    function syncMovies(view) {
        var resultEl = view.querySelector('.syncMoviesResult');
        var btn = view.querySelector('.btnSyncMovies');
        btn.disabled = true;
        resultEl.innerHTML = '<span style="opacity:0.5;">Starting movie sync...</span>';

        var pollId = pollSyncProgress(view, 'Movies');

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/Sync/Movies'),
            dataType: 'json'
        }).then(function (result) {
            clearInterval(pollId);
            btn.disabled = false;
            renderSyncResult(resultEl, result);
        }).catch(function () {
            clearInterval(pollId);
            btn.disabled = false;
            setPillResult(resultEl, false, 'Movie sync request failed. Check server logs for details.');
        });
    }

    function syncDocumentaries(view) {
        syncContent(view, {
            result: '.syncDocumentariesResult',
            button: '.btnSyncDocumentaries',
            progressType: 'Documentaries',
            url: 'XC2EMBY/Sync/Documentaries',
            starting: 'Starting documentary sync...',
            fail: 'Documentary sync request failed. Check server logs for details.'
        });
    }

    function syncSeries(view) {
        var resultEl = view.querySelector('.syncSeriesResult');
        var btn = view.querySelector('.btnSyncSeries');
        btn.disabled = true;
        resultEl.innerHTML = '<span style="opacity:0.5;">Starting series sync...</span>';

        var pollId = pollSyncProgress(view, 'Series');

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/Sync/Series'),
            dataType: 'json'
        }).then(function (result) {
            clearInterval(pollId);
            btn.disabled = false;
            renderSyncResult(resultEl, result);
        }).catch(function () {
            clearInterval(pollId);
            btn.disabled = false;
            setPillResult(resultEl, false, 'Series sync request failed. Check server logs for details.');
        });
    }

    function syncDocuSeries(view) {
        syncContent(view, {
            result: '.syncDocuSeriesResult',
            button: '.btnSyncDocuSeries',
            progressType: 'DocuSeries',
            url: 'XC2EMBY/Sync/DocuSeries',
            starting: 'Starting docu series sync...',
            fail: 'Docu Series sync request failed. Check server logs for details.'
        });
    }

    function syncContent(view, options) {
        var resultEl = view.querySelector(options.result);
        var btn = view.querySelector(options.button);
        btn.disabled = true;
        resultEl.innerHTML = '<span style="opacity:0.5;">' + options.starting + '</span>';

        var pollId = pollSyncProgress(view, options.progressType);
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl(options.url),
            dataType: 'json'
        }).then(function (result) {
            clearInterval(pollId);
            btn.disabled = false;
            renderSyncResult(resultEl, result);
        }).catch(function () {
            clearInterval(pollId);
            btn.disabled = false;
            setPillResult(resultEl, false, options.fail);
        });
    }

    function stopSync(view, resultSelector, library) {
        var resultEl = view.querySelector(resultSelector);
        resultEl.innerHTML = '<span style="opacity:0.5;">Stopping sync...</span>';

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/Sync/Stop'),
            contentType: 'application/json',
            data: JSON.stringify({ Library: library }),
            dataType: 'json'
        }).then(function (result) {
            setPillResult(resultEl, !!result.Success, result.Message || 'Stop requested.');
        }).catch(function () {
            setPillResult(resultEl, false, 'Stop request failed. Check server logs for details.');
        });
    }

    function openSelectiveDelete(view, type) {
        var map = {
            Movies:        { label: 'Movies',       panelClass: '.selectiveDeleteMoviesPanel' },
            Documentaries: { label: 'Documentaries', panelClass: '.selectiveDeleteDocumentariesPanel' },
            Series:        { label: 'TV Shows',      panelClass: '.selectiveDeleteSeriesPanel' },
            DocuSeries:    { label: 'Docu-Series',   panelClass: '.selectiveDeleteDocuSeriesPanel' }
        };
        var entry = map[type];
        var panel = view.querySelector(entry.panelClass);
        if (!panel) return;

        // Toggle: if already open with content, close it
        if (panel.style.display !== 'none' && panel.style.display !== '') {
            panel.style.display = 'none';
            return;
        }

        panel.style.display = 'block';
        panel.innerHTML =
            '<div style="margin-top:0.6em; padding:0.8em; border:1px solid rgba(128,128,128,0.2); border-radius:6px;">' +
            '<div style="display:flex; align-items:center; gap:0.5em; margin-bottom:0.5em;">' +
            '<input type="text" class="sdSearchInput emby-input" placeholder="Search ' + entry.label + '..." style="flex:1; padding:0.3em 0.5em; font-size:0.9em;" />' +
            '<button type="button" class="sdRefreshBtn button-secondary" style="font-size:0.8em; padding:0.3em 0.6em;">Refresh</button>' +
            '<button type="button" class="sdCloseBtn button-secondary" style="font-size:0.8em; padding:0.3em 0.6em;">✕</button>' +
            '</div>' +
            '<div class="sdStatus" style="font-size:0.85em; opacity:0.5;">Loading...</div>' +
            '<div class="sdList" style="max-height:260px; overflow-y:auto; margin:0.4em 0;"></div>' +
            '<div style="display:flex; gap:0.5em; align-items:center; flex-wrap:wrap;">' +
            '<button type="button" class="sdSelectAllBtn button-secondary" style="font-size:0.8em; padding:0.3em 0.6em;" disabled>Select all</button>' +
            '<button type="button" class="sdDeselectAllBtn button-secondary" style="font-size:0.8em; padding:0.3em 0.6em;" disabled>Deselect all</button>' +
            '<button type="button" class="sdDeleteBtn" style="background:#c0392b; color:white; border:none; border-radius:4px; padding:0.3em 0.8em; font-size:0.85em; cursor:pointer; font-weight:600;" disabled>Delete selected</button>' +
            '<span class="sdDeleteResult" style="font-size:0.85em;"></span>' +
            '</div>' +
            '</div>';

        var searchInput   = panel.querySelector('.sdSearchInput');
        var statusEl      = panel.querySelector('.sdStatus');
        var listEl        = panel.querySelector('.sdList');
        var selectAllBtn  = panel.querySelector('.sdSelectAllBtn');
        var deselectAllBtn = panel.querySelector('.sdDeselectAllBtn');
        var deleteBtn     = panel.querySelector('.sdDeleteBtn');
        var resultEl      = panel.querySelector('.sdDeleteResult');
        var allNames      = [];

        function renderList(filter) {
            filter = (filter || '').toLowerCase();
            var visible = filter ? allNames.filter(function (n) { return n.toLowerCase().indexOf(filter) >= 0; }) : allNames;
            if (visible.length === 0) {
                listEl.innerHTML = '<div style="opacity:0.5; font-size:0.85em; padding:0.3em;">No items match.</div>';
                return;
            }
            var html = '';
            for (var i = 0; i < visible.length; i++) {
                html += '<div style="display:flex; align-items:center; padding:0.15em 0;">' +
                    '<label style="display:flex; align-items:center; gap:0.4em; font-size:0.88em; cursor:pointer; width:100%;">' +
                    '<input type="checkbox" class="sdItemCheckbox" data-name="' + escapeHtml(visible[i]) + '" style="flex-shrink:0;" />' +
                    '<span style="word-break:break-word;">' + escapeHtml(visible[i]) + '</span>' +
                    '</label></div>';
            }
            listEl.innerHTML = html;
        }

        function loadItems() {
            statusEl.textContent = 'Loading...';
            statusEl.style.opacity = '0.5';
            listEl.innerHTML = '';
            selectAllBtn.disabled = true;
            deselectAllBtn.disabled = true;
            deleteBtn.disabled = true;
            allNames = [];

            ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/Content/Items', { type: type }))
                .then(function (result) {
                    if (!result.Success || !result.Names || result.Names.length === 0) {
                        statusEl.textContent = result.Message || 'No items found.';
                        statusEl.style.opacity = '0.5';
                        return;
                    }
                    allNames = result.Names;
                    statusEl.textContent = allNames.length + ' item(s)';
                    statusEl.style.opacity = '1';
                    renderList(searchInput.value);
                    selectAllBtn.disabled = false;
                    deselectAllBtn.disabled = false;
                    deleteBtn.disabled = false;
                })
                .catch(function () {
                    statusEl.textContent = 'Failed to load items.';
                    statusEl.style.color = '#cc0000';
                    statusEl.style.opacity = '1';
                });
        }

        panel.querySelector('.sdCloseBtn').addEventListener('click', function () {
            panel.style.display = 'none';
        });
        panel.querySelector('.sdRefreshBtn').addEventListener('click', loadItems);

        searchInput.addEventListener('input', function () {
            renderList(this.value);
        });

        selectAllBtn.addEventListener('click', function () {
            var boxes = listEl.querySelectorAll('.sdItemCheckbox');
            for (var i = 0; i < boxes.length; i++) boxes[i].checked = true;
        });
        deselectAllBtn.addEventListener('click', function () {
            var boxes = listEl.querySelectorAll('.sdItemCheckbox');
            for (var i = 0; i < boxes.length; i++) boxes[i].checked = false;
        });

        deleteBtn.addEventListener('click', function () {
            var boxes = listEl.querySelectorAll('.sdItemCheckbox:checked');
            var names = [];
            for (var i = 0; i < boxes.length; i++) names.push(boxes[i].getAttribute('data-name'));
            if (names.length === 0) {
                resultEl.textContent = 'Nothing selected.';
                return;
            }

            resultEl.innerHTML =
                '<span style="font-size:0.88em; opacity:0.7;">Delete ' + names.length + ' item(s)?</span> ' +
                '<button type="button" class="sdConfirmYes" style="background:#c0392b; color:white; border:none; border-radius:4px; padding:0.2em 0.6em; font-size:0.82em; cursor:pointer; font-weight:600; margin-left:0.4em;">Yes</button> ' +
                '<button type="button" class="sdConfirmNo button-secondary" style="font-size:0.82em; padding:0.2em 0.5em; border:1px solid rgba(128,128,128,0.3); border-radius:4px; background:transparent; color:inherit; cursor:pointer; margin-left:0.2em;">Cancel</button>';

            resultEl.querySelector('.sdConfirmNo').addEventListener('click', function () {
                resultEl.innerHTML = '';
            });

            resultEl.querySelector('.sdConfirmYes').addEventListener('click', function () {
                deleteBtn.disabled = true;
                resultEl.innerHTML = '<span style="opacity:0.5; font-size:0.85em;">Deleting ' + names.length + ' item(s)...</span>';

                ApiClient.ajax({
                    type: 'DELETE',
                    url: ApiClient.getUrl('XC2EMBY/Content/Items'),
                    contentType: 'application/json',
                    data: JSON.stringify({ Type: type, Names: names }),
                    dataType: 'json'
                }).then(function (result) {
                    deleteBtn.disabled = false;
                    setPillResult(resultEl, result.Success, result.Message);
                    if (result.Success) loadItems();
                }).catch(function () {
                    deleteBtn.disabled = false;
                    setPillResult(resultEl, false, 'Delete request failed.');
                });
            });
        });

        loadItems();
    }

    function refreshCache(view, resultSelector) {
        var resultEl = view.querySelector(resultSelector || '.refreshCacheResult');
        resultEl.innerHTML = '<span style="opacity:0.5;">Refreshing cache...</span>';

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/RefreshCache')
        }).then(function () {
            setPillResult(resultEl, true, 'Cache refresh requested successfully.');
        }).catch(function () {
            setPillResult(resultEl, false, 'Failed to refresh cache.');
        });
    }

    function clearCodecCache(view) {
        var resultEl = view.querySelector('.clearCodecCacheResult');
        resultEl.innerHTML = '<span style="opacity:0.5;">Clearing codec cache...</span>';

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/ClearCodecCache')
        }).then(function () {
            setPillResult(resultEl, true, 'Codec cache cleared. Channels will be re-probed on next tune.');
        }).catch(function () {
            setPillResult(resultEl, false, 'Failed to clear codec cache.');
        });
    }

    // ---- Dashboard ----

    var dashboardPollId = null;

    function loadDashboard(view) {
        var apiUrl = ApiClient.getUrl('XC2EMBY/Dashboard');

        ApiClient.getJSON(apiUrl).then(function (data) {
            loadDashboard._retries = 0;
            renderDashboardStatus(view, data);

            // Auto-bust browser cache when plugin was updated.
            // localStorage remembers the last-seen version; if the server
            // reports a different one, pre-warm both resources and reload.
            var prevVer = localStorage.getItem('xtream-plugin-version');
            if (data.PluginVersion && prevVer && data.PluginVersion !== prevVer
                && !sessionStorage.getItem('xtream-cache-bust')) {
                sessionStorage.setItem('xtream-cache-bust', '1');
                var v = document.documentElement.getAttribute('data-appversion') || '';
                Promise.all([
                    fetch('configurationpage?name=xtreamconfig101&v=' + v, { cache: 'reload' }),
                    fetch('configurationpage?name=xtreamconfigjs101&v=' + v, { cache: 'reload' })
                ]).then(function () { location.reload(); });
                return;
            }
            if (data.PluginVersion) localStorage.setItem('xtream-plugin-version', data.PluginVersion);
            sessionStorage.removeItem('xtream-cache-bust');

            renderLibraryStats(view, data);
            renderDashboardHistory(view, data);

            if (data.IsRunning) {
                startDashboardProgressPolling(view);
            } else {
                stopDashboardProgressPolling();
                view.querySelector('.dashboardLiveProgress').style.display = 'none';
            }
        }).catch(function () {
            if ((loadDashboard._retries = (loadDashboard._retries || 0) + 1) <= 5) {
                setTimeout(function () { loadDashboard(view); }, 4000);
            }
        });

        loadFailedItems(view);
        loadPendingOrphans(view);
    }

    function renderPendingOrphanGroups(groups) {
        return groups.map(function (group) {
            var paths = group.Paths || [];
            return '<details style="margin:0.35em 0;">' +
                '<summary style="cursor:pointer;">' + escapeHtml(group.Library || 'Unrecognized library') +
                ' (' + paths.length + ')</summary>' +
                '<pre style="max-height:16em; overflow:auto; margin:0.25em 0; padding:0.4em; font:0.85em monospace; white-space:pre-wrap; overflow-wrap:anywhere;">' +
                escapeHtml(paths.join('\n')) + '</pre></details>';
        }).join('');
    }

    function loadPendingOrphans(view) {
        var card = view.querySelector('.dashboardPendingOrphansCard');
        if (!card || card.orphanActionPending) return;
        var commitBtn = view.querySelector('.btnCommitOrphans');
        var dismissBtn = view.querySelector('.btnDismissOrphans');
        var content = view.querySelector('.dashboardPendingOrphansContent');
        var revision = (card.orphanReadRevision || 0) + 1;
        card.orphanReadRevision = revision;
        card.orphanReview = null;
        commitBtn.disabled = true;
        dismissBtn.disabled = true;

        return ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/Sync/PendingOrphans')).then(function (result) {
            if (card.orphanReadRevision !== revision) return;
            var count = result && Number(result.Count);
            if (!count) {
                card.style.display = 'none';
                return;
            }
            var groups = result.Groups || [{ Library: 'Staged files', Paths: result.Paths || [] }];
            content.innerHTML = '<div style="margin-bottom:0.4em;">' + count + ' STRM files staged for review.</div>' +
                renderPendingOrphanGroups(groups);
            card.style.display = '';
            dismissBtn.disabled = false;
            if (result.ReviewToken) {
                card.orphanReview = { count: count, token: result.ReviewToken };
                commitBtn.disabled = false;
            }
        }).catch(function () {
            if (card.orphanReadRevision !== revision) return;
            content.textContent = 'Could not load staged files. Reopen Dashboard to try again.';
        });
    }

    function commitPendingOrphans(view) {
        var card = view.querySelector('.dashboardPendingOrphansCard');
        var review = card.orphanReview;
        if (!review || card.orphanActionPending || !window.confirm(
            'Delete up to ' + review.count + ' staged XC2EMBY STRM files? Only files that still pass the safety checks will be removed.')) return;
        return runOrphanReviewAction(view, {
            type: 'POST', contentType: 'application/json', data: JSON.stringify({ ReviewToken: review.token })
        });
    }

    function dismissPendingOrphans(view) {
        runOrphanReviewAction(view, { type: 'DELETE' });
    }

    function runOrphanReviewAction(view, request) {
        var card = view.querySelector('.dashboardPendingOrphansCard');
        if (card.orphanActionPending) return;
        var result = view.querySelector('.pendingOrphansResult');
        var commitBtn = view.querySelector('.btnCommitOrphans');
        var dismissBtn = view.querySelector('.btnDismissOrphans');
        var commit = request.type === 'POST';
        card.orphanActionPending = true;
        card.orphanReview = null;
        card.orphanReadRevision = (card.orphanReadRevision || 0) + 1;
        commitBtn.disabled = dismissBtn.disabled = true;
        result.textContent = commit ? 'Checking and deleting staged files…' : 'Dismissing without deleting…';
        request.url = ApiClient.getUrl('XC2EMBY/Sync/PendingOrphans');
        request.dataType = 'json';
        return ApiClient.ajax(request).then(function (data) {
            setPillResult(result, !!data.Success, data.Message);
        }).catch(function () {
            setPillResult(result, false, 'Request failed. Recheck the staged list before trying again.');
        }).then(function () {
            card.orphanActionPending = false;
            if (commit) loadDashboard(view);
            else loadPendingOrphans(view);
        });
    }

    function loadFailedItems(view) {
        var card = view.querySelector('.dashboardFailedItemsCard');
        if (!card) return;

        ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/Sync/FailedItems')).then(function (items) {
            if (!items || items.length === 0) {
                card.style.display = 'none';
                return;
            }
            card.style.display = '';
            var content = view.querySelector('.dashboardFailedItemsContent');
            var rows = items.map(function (item) {
                var time = item.FailedAt ? formatTimeAgo(new Date(item.FailedAt)) : '';
                return '<tr>' +
                    '<td style="padding:0.4em 0.6em; opacity:0.7;">' + (item.ItemType || '') + '</td>' +
                    '<td style="padding:0.4em 0.6em;">' + escapeHtml(item.Name || '') + '</td>' +
                    '<td style="padding:0.4em 0.6em; opacity:0.7; font-size:0.85em;">' + escapeHtml(item.ErrorMessage || '') + '</td>' +
                    '<td style="padding:0.4em 0.6em; opacity:0.6; font-size:0.85em; white-space:nowrap;">' + time + '</td>' +
                    '</tr>';
            }).join('');
            content.innerHTML = '<table style="width:100%; border-collapse:collapse; font-size:0.9em;">' +
                '<thead><tr>' +
                '<th style="text-align:left; padding:0.4em 0.6em; opacity:0.6; border-bottom:1px solid rgba(128,128,128,0.2);">Type</th>' +
                '<th style="text-align:left; padding:0.4em 0.6em; opacity:0.6; border-bottom:1px solid rgba(128,128,128,0.2);">Name</th>' +
                '<th style="text-align:left; padding:0.4em 0.6em; opacity:0.6; border-bottom:1px solid rgba(128,128,128,0.2);">Error</th>' +
                '<th style="text-align:left; padding:0.4em 0.6em; opacity:0.6; border-bottom:1px solid rgba(128,128,128,0.2);">When</th>' +
                '</tr></thead><tbody>' + rows + '</tbody></table>';
        }).catch(function () {
            card.style.display = 'none';
        });
    }

    function retryFailed(view) {
        var btn = view.querySelector('.btnRetryFailed');
        var result = view.querySelector('.retryFailedResult');
        if (btn) btn.disabled = true;
        if (result) result.textContent = 'Retrying...';

        ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('XC2EMBY/Sync/RetryFailed') })
            .then(function (data) {
                if (result) result.textContent = data.Message || 'Done.';
                loadFailedItems(view);
                loadDashboard(view);
                if (btn) btn.disabled = false;
            })
            .catch(function () {
                if (result) result.textContent = 'Retry request failed.';
                if (btn) btn.disabled = false;
            });
    }

    function clearFailedItems(view) {
        var btn = view.querySelector('.btnClearFailedItems');
        var result = view.querySelector('.retryFailedResult');
        if (btn) btn.disabled = true;
        if (result) result.textContent = 'Clearing failed items...';

        ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('XC2EMBY/Sync/ClearFailedItems') })
            .then(function (data) {
                if (result) result.textContent = data.Message || 'Failed items cleared.';
                loadFailedItems(view);
                if (btn) btn.disabled = false;
            })
            .catch(function () {
                if (result) result.textContent = 'Clear failed items request failed.';
                if (btn) btn.disabled = false;
            });
    }

    function clearSyncHistory(view) {
        var btn = view.querySelector('.btnClearSyncHistory');
        var result = view.querySelector('.clearSyncHistoryResult');
        if (btn) btn.disabled = true;
        if (result) result.textContent = 'Clearing sync history...';

        ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('XC2EMBY/Sync/ClearHistory') })
            .then(function (data) {
                if (result) result.textContent = data.Message || 'Sync history cleared.';
                loadDashboard(view);
                if (btn) btn.disabled = false;
            })
            .catch(function () {
                if (result) result.textContent = 'Clear sync history request failed.';
                if (btn) btn.disabled = false;
            });
    }

    function setUpdateStatus(view, message, isGood) {
        var status = view.querySelector('.pluginUpdateStatus');
        if (!status) return;
        status.textContent = message || '';
        status.style.color = isGood === false ? '#e74c3c' : '';
        status.style.opacity = message ? '0.8' : '0.65';
    }

    function checkPluginUpdate(view) {
        var btn = view.querySelector('.btnCheckUpdate');
        var installBtn = view.querySelector('.btnInstallUpdate');
        if (btn) btn.disabled = true;
        if (installBtn) installBtn.style.display = 'none';
        setUpdateStatus(view, 'Checking...', null);

        ApiClient.ajax({
            type: 'GET',
            url: ApiClient.getUrl('XC2EMBY/CheckUpdate'),
            dataType: 'json'
        }).then(function (result) {
            if (btn) btn.disabled = false;

            if (result && result.Error) {
                setUpdateStatus(view, result.Error, false);
                return;
            }

            if (result && result.UpdateAvailable) {
                var latest = result.LatestVersion ? 'v' + result.LatestVersion : 'latest';
                setUpdateStatus(view, latest + ' available', true);
                if (installBtn) installBtn.style.display = '';
                return;
            }

            var current = result && result.CurrentVersion ? 'v' + result.CurrentVersion : 'current';
            setUpdateStatus(view, current + ' is current', true);
        }).catch(function () {
            if (btn) btn.disabled = false;
            setUpdateStatus(view, 'Update check failed.', false);
        });
    }

    function installPluginUpdate(view) {
        var checkBtn = view.querySelector('.btnCheckUpdate');
        var installBtn = view.querySelector('.btnInstallUpdate');
        if (checkBtn) checkBtn.disabled = true;
        if (installBtn) installBtn.disabled = true;
        setUpdateStatus(view, 'Installing...', null);

        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('XC2EMBY/InstallUpdate'),
            dataType: 'json'
        }).then(function (result) {
            if (checkBtn) checkBtn.disabled = false;
            if (installBtn) installBtn.disabled = false;

            if (result && result.Success) {
                if (installBtn) installBtn.style.display = 'none';
                setUpdateStatus(view, result.Message || 'Update installed. Restart Emby.', true);
                return;
            }

            setUpdateStatus(view, (result && result.Message) || 'Install failed.', false);
        }).catch(function () {
            if (checkBtn) checkBtn.disabled = false;
            if (installBtn) installBtn.disabled = false;
            setUpdateStatus(view, 'Install request failed.', false);
        });
    }

    function renderDashboardStatus(view, data) {
        var versionEl = view.querySelector('.pluginVersion');
        if (versionEl && data.PluginVersion) {
            versionEl.textContent = 'v' + data.PluginVersion;
        }

        var container = view.querySelector('.dashboardStatusContent');
        var statsContainer = view.querySelector('.dashboardStatusStats');

        if (!data.LastSync) {
            container.innerHTML = '<span class="status-badge idle">No syncs yet</span>';
            statsContainer.style.display = 'none';
            return;
        }

        var last = data.LastSync;
        var badgeClass = last.Success ? 'success' : 'failed';
        var badgeText = last.Success ? 'Success' : 'Failed';

        var duration = Math.round((new Date(last.EndTime) - new Date(last.StartTime)) / 1000);
        var durationText = duration >= 60
            ? Math.floor(duration / 60) + 'm ' + (duration % 60) + 's'
            : duration + 's';

        container.innerHTML =
            '<span class="status-badge ' + badgeClass + '">' + badgeText + '</span>' +
            '<span style="margin-left:0.8em; opacity:0.6; font-size:0.9em;">' + formatTimeAgo(new Date(last.EndTime)) + ' (' + durationText + ')</span>';

        // Find the most recent history entry for each content type independently
        var lastMovies = null, lastDocs = null, lastSeries = null, lastDocuSeries = null;
        var allHistory = data.History || [];
        for (var i = 0; i < allHistory.length; i++) {
            var e = allHistory[i];
            if (!lastMovies && e.WasMovieSync) lastMovies = e;
            if (!lastDocs && e.WasDocumentarySync) lastDocs = e;
            if (!lastSeries && e.WasSeriesSync) lastSeries = e;
            if (!lastDocuSeries && e.WasDocuSeriesSync) lastDocuSeries = e;
            if (lastMovies && lastDocs && lastSeries && lastDocuSeries) break;
        }

        function statTile(value, label, color) {
            return '<div class="dashboard-stat"><div class="stat-value" style="color:' + (color || accentColor) + ';">' + value + '</div><div class="stat-label">' + label + '</div></div>';
        }
        function syncSection(label, added, skipped, deleted, failed, titleSummary, titleArray, addedCount) {
            var html = '<div style="padding:0.15em 0;">';
            html += '<div style="font-size:0.72em; font-weight:600; opacity:0.45; text-transform:uppercase; letter-spacing:0.06em; margin-bottom:0.35em;">' + label + '</div>';
            html += '<div style="display:grid; grid-template-columns:repeat(4,1fr); gap:0.5em;">';
            html += statTile(added > 0 ? '+' + added : '0', 'Added', added > 0 ? accentColor : '#aaa');
            html += statTile(skipped > 0 ? skipped : '0', 'Skipped', '#aaa');
            html += statTile(deleted > 0 ? deleted : '0', 'Deleted', deleted > 0 ? '#e74c3c' : '#aaa');
            html += statTile(failed > 0 ? failed : '0', 'Failed', failed > 0 ? '#cc0000' : accentColor);
            html += '</div>';
            if (addedCount > 0 && titleArray && titleArray.length) {
                html += '<details style="margin-top:0.35em; font-size:0.82em; opacity:0.65;">' +
                    '<summary style="cursor:pointer;">' + titleSummary + '</summary>' +
                    '<ul style="margin:0.3em 0 0 1em; padding:0; max-height:160px; overflow-y:auto;">' +
                    titleArray.map(function(t) { return '<li>' + escapeHtml(t) + '</li>'; }).join('') +
                    (addedCount > titleArray.length
                        ? '<li style="opacity:0.5;">\u2026and ' + (addedCount - titleArray.length) + ' more</li>'
                        : '') +
                    '</ul></details>';
            }
            html += '</div>';
            return html;
        }

        var lib = data.LibraryStats || {};
        var statsHtml = '';

        var showMovies     = !!(lastMovies     || data.SyncMovies);
        var showDocs       = !!(lastDocs       || data.SyncDocumentaries);
        var showSeries     = !!(lastSeries     || data.SyncSeries);
        var showDocuSeries = !!(lastDocuSeries || data.SyncDocuSeries);

        if (showMovies || showDocs || showSeries || showDocuSeries) {
            var sections = [];
            if (showMovies) {
                var mAdded = lastMovies ? (lastMovies.MoviesAdded   || 0) : 0;
                sections.push(syncSection('Movies',
                    mAdded,
                    lastMovies ? (lastMovies.MoviesSkipped  || 0) : 0,
                    lastMovies ? (lastMovies.MoviesDeleted  || 0) : 0,
                    lastMovies ? (lastMovies.MoviesFailed   || 0) : 0,
                    'Show added movie titles', lastMovies && lastMovies.AddedMovieTitles, mAdded));
            }
            if (showDocs) {
                var dAdded = lastDocs ? (lastDocs.MoviesAdded   || 0) : 0;
                sections.push(syncSection('Documentaries',
                    dAdded,
                    lastDocs ? (lastDocs.MoviesSkipped  || 0) : 0,
                    lastDocs ? (lastDocs.MoviesDeleted  || 0) : 0,
                    lastDocs ? (lastDocs.MoviesFailed   || 0) : 0,
                    'Show added documentary titles', lastDocs && lastDocs.AddedMovieTitles, dAdded));
            }
            if (showSeries) {
                var sAdded   = lastSeries ? (lastSeries.EpisodeAdded  || 0) : 0;
                var sTitles  = lastSeries && lastSeries.AddedSeriesTitles;
                sections.push(syncSection('TV Shows',
                    sAdded,
                    lastSeries ? (lastSeries.EpisodeSkipped  || 0) : 0,
                    lastSeries ? (lastSeries.EpisodeDeleted  || 0) : 0,
                    lastSeries ? (lastSeries.EpisodeFailed   || 0) : 0,
                    'Show added series titles', sTitles, sTitles ? sTitles.length : 0));
            }
            if (showDocuSeries) {
                var dsAdded  = lastDocuSeries ? (lastDocuSeries.EpisodeAdded  || 0) : 0;
                var dsTitles = lastDocuSeries && lastDocuSeries.AddedSeriesTitles;
                sections.push(syncSection('Docu Series',
                    dsAdded,
                    lastDocuSeries ? (lastDocuSeries.EpisodeSkipped  || 0) : 0,
                    lastDocuSeries ? (lastDocuSeries.EpisodeDeleted  || 0) : 0,
                    lastDocuSeries ? (lastDocuSeries.EpisodeFailed   || 0) : 0,
                    'Show added docu-series titles', dsTitles, dsTitles ? dsTitles.length : 0));
            }
            statsHtml += sections.join('<div style="border-top:1px solid rgba(128,128,128,0.12); margin:0.5em 0;"></div>');
        }

        if (data.AutoSyncOn && data.NextSyncTime) {
            var delta = new Date(data.NextSyncTime) - new Date();
            if (delta > 0) {
                var hrs = Math.floor(delta / 3600000);
                var mins = Math.floor((delta % 3600000) / 60000);
                statsHtml += '<div style="margin-top:0.6em; font-size:0.82em; opacity:0.5;">' +
                    (hrs > 0 ? 'Next sync in ' + hrs + 'h ' + mins + 'm' : 'Next sync in ' + mins + 'm') + '</div>';
            }
        }

        if (statsHtml) {
            statsContainer.innerHTML = statsHtml;
            statsContainer.style.display = 'block';
        } else {
            statsContainer.style.display = 'none';
        }
    }

    function renderLibraryStats(view, data) {
        var container = view.querySelector('.dashboardLibraryContent');
        var stats = data.LibraryStats || {};

        function libTile(value, label, sub, extraStyle) {
            return '<div class="dashboard-stat"' + (extraStyle ? ' style="' + extraStyle + '"' : '') + '>' +
                '<div class="stat-value">' + value + '</div>' +
                '<div class="stat-label">' + label +
                    (sub ? '<br><span style="opacity:0.5; font-size:0.85em;">' + sub + '</span>' : '') +
                '</div>' +
            '</div>';
        }

        // Compact grid across the four library buckets plus Live TV.
        var html = '<div style="display:grid; grid-template-columns: repeat(3, 1fr); gap: 0.5em;">';
        html += libTile(stats.MovieCount || 0, 'Movies');
        html += libTile(stats.DocumentaryCount || 0, 'Documentaries');
        html += libTile(stats.LiveTvChannels || 0, 'Live TV');
        html += libTile(stats.SeriesCount || 0, 'Shows');
        html += libTile(stats.SeasonCount || 0, 'Seasons');
        html += libTile(stats.EpisodeCount || 0, 'Episodes');
        html += libTile(stats.DocuSeriesCount || 0, 'Docu Series');
        html += libTile(stats.DocuSeasonCount || 0, 'Docu Seasons');
        html += libTile(stats.DocuEpisodeCount || 0, 'Docu Episodes');
        html += '</div>';

        container.innerHTML = html;
    }

    function renderDashboardHistory(view, data) {
        var container = view.querySelector('.dashboardHistoryContent');
        var clearBtn = view.querySelector('.btnClearSyncHistory');
        var hasHistory = !!(data.History && data.History.length > 0);
        updateSyncCTAEmphasis(view, hasHistory);
        if (clearBtn) clearBtn.style.display = hasHistory ? '' : 'none';

        if (!hasHistory) {
            container.innerHTML = '<div style="opacity:0.5;">No sync history yet</div>';
            return;
        }

        var html = '<table class="dashboard-history-table">';
        html += '<thead><tr><th>Time</th><th>Status</th><th>Type</th><th>Duration</th><th>Stats</th></tr></thead>';
        html += '<tbody>';

        function historyVodStats(e) {
            // MoviesTotal is the provider catalog size processed by the sync.
            // Orphans are files outside that catalog, so subtracting their
            // deletion count can produce a meaningless negative total.
            var total = e.MoviesTotal || 0;
            return total +
                ' <span style="opacity:0.5;">(' +
                '<span style="color:' + accentColor + '; opacity:1;">+' + (e.MoviesAdded || 0) + '</span> ' +
                '<span style="color:#e74c3c; opacity:1;">-' + (e.MoviesDeleted || 0) + '</span>, ' +
                (e.MoviesFailed || 0) + ' fail' +
                ')</span>';
        }
        function historySeriesStats(e) {
            return (e.EpisodeTotal || 0) +
                ' ep <span style="opacity:0.5;">(' +
                '<span style="color:' + accentColor + '; opacity:1;">+' + (e.EpisodeAdded || 0) + '</span> ' +
                '<span style="color:#e74c3c; opacity:1;">-' + (e.EpisodeDeleted || 0) + '</span>, ' +
                (e.EpisodeSuperseded ? e.EpisodeSuperseded + ' superseded, ' : '') +
                (e.EpisodeSkipped || 0) + ' skip, ' +
                (e.EpisodeFailed || 0) + ' fail' +
                ')</span>';
        }

        for (var i = 0; i < data.History.length; i++) {
            var entry = data.History[i];
            var badgeClass = entry.Success ? 'success' : 'failed';
            var badgeText = entry.Success ? 'Success' : 'Failed';
            var dur = Math.round((new Date(entry.EndTime) - new Date(entry.StartTime)) / 1000);
            var durationText = dur >= 60 ? Math.floor(dur / 60) + 'm ' + (dur % 60) + 's' : dur + 's';

            var typeLabel, statsCol;
            if (entry.WasMovieSync) {
                typeLabel = 'Movies'; statsCol = historyVodStats(entry);
            } else if (entry.WasDocumentarySync) {
                typeLabel = 'Documentaries'; statsCol = historyVodStats(entry);
            } else if (entry.WasSeriesSync) {
                typeLabel = 'TV Shows'; statsCol = historySeriesStats(entry);
            } else if (entry.WasDocuSeriesSync) {
                typeLabel = 'Docu-Series'; statsCol = historySeriesStats(entry);
            } else {
                typeLabel = 'Sync'; statsCol = '';
            }

            html += '<tr>';
            html += '<td>' + formatTimeAgo(new Date(entry.EndTime)) + '</td>';
            html += '<td><span class="status-badge ' + badgeClass + '">' + badgeText + '</span></td>';
            html += '<td style="opacity:0.7; font-size:0.88em;">' + typeLabel + '</td>';
            html += '<td>' + durationText + '</td>';
            html += '<td>' + statsCol + '</td>';
            html += '</tr>';
            if (!entry.Success) {
                var reason = entry.FailureReason || 'No failure reason was recorded by this older plugin version. Check the server log for details.';
                var preview = reason.length > 160 ? reason.slice(0, 160) + '...' : reason;
                var itemFailures = (entry.MoviesFailed || 0) + (entry.SeriesFailed || entry.EpisodeFailed || 0);
                html += '<tr class="sync-failure-reason"><td colspan="5" style="white-space:normal; overflow-wrap:anywhere;">' +
                    '<details><summary style="cursor:pointer; color:#e74c3c;">' + escapeHtml(preview) + '</summary>' +
                    '<div style="white-space:pre-wrap; margin:0.5em 0;">' + escapeHtml(reason) + '</div>' +
                    (itemFailures === 0 ? '<div style="opacity:0.7; margin-bottom:0.5em;">Sync-level failure; no individual item failures were recorded.</div>' : '') +
                    '</details></td></tr>';
            }
        }

        html += '</tbody></table>';
        container.innerHTML = html;
    }

    function startDashboardProgressPolling(view) {
        stopDashboardProgressPolling();
        var progressCard = view.querySelector('.dashboardLiveProgress');
        progressCard.style.display = 'block';

        dashboardPollId = setInterval(function () {
            var apiUrl = ApiClient.getUrl('XC2EMBY/Sync/Status');
            ApiClient.getJSON(apiUrl).then(function (status) {
                var movieProg = status.Movies;
                var docProg   = status.Documentaries;
                var seriesProg = status.Series;
                var docuProg  = status.DocuSeries;
                var isRunning = (movieProg && movieProg.IsRunning) ||
                                (docProg   && docProg.IsRunning)   ||
                                (seriesProg && seriesProg.IsRunning) ||
                                (docuProg  && docuProg.IsRunning);

                if (!isRunning) {
                    stopDashboardProgressPolling();
                    progressCard.style.display = 'none';
                    loadDashboard(view);
                    return;
                }

                var active = (movieProg  && movieProg.IsRunning)  ? movieProg  :
                             (docProg    && docProg.IsRunning)    ? docProg    :
                             (seriesProg && seriesProg.IsRunning) ? seriesProg :
                             docuProg;
                var display = getSyncProgressDisplay(active);

                view.querySelector('.dashboardProgressPhase').textContent = active.Phase || 'Working...';
                view.querySelector('.dashboardProgressBarFill').style.width = display.percent + '%';
                view.querySelector('.dashboardProgressDetail').textContent = display.detail;
            }).catch(function () { });
        }, 500);
    }

    function stopDashboardProgressPolling() {
        if (dashboardPollId) {
            clearInterval(dashboardPollId);
            dashboardPollId = null;
        }
        stopHealthPolling();
    }

    function dashboardSyncAll(instance) {
        var view = instance.view;
        var btn = view.querySelector('.btnDashboardSyncAll');
        var resultEl = view.querySelector('.dashboardSyncAllResult');
        btn.disabled = true;
        resultEl.innerHTML = '<span style="opacity:0.5;">Starting sync...</span>';

        ApiClient.getPluginConfiguration(pluginId).then(function (config) {
            var jobs = [];
            if (config.SyncMovies) jobs.push({ label: 'Movies', url: 'XC2EMBY/Sync/Movies' });
            if (config.SyncDocumentaries) jobs.push({ label: 'Documentaries', url: 'XC2EMBY/Sync/Documentaries' });
            if (config.SyncSeries) jobs.push({ label: 'TV Shows', url: 'XC2EMBY/Sync/Series' });
            if (config.SyncDocuSeries) jobs.push({ label: 'Docu Series', url: 'XC2EMBY/Sync/DocuSeries' });

            if (jobs.length === 0) {
                btn.disabled = false;
                setPillResult(resultEl, false, 'Nothing to sync. Enable a sync section first.');
                return;
            }

            startDashboardProgressPolling(view);

            var parts = [];
            var overallSuccess = true;
            var chain = Promise.resolve();
            jobs.forEach(function (job) {
                chain = chain.then(function () {
                    resultEl.innerHTML = '<span style="opacity:0.5;">' + escapeHtml(parts.join(' | ')) + (parts.length ? ' \u2014 ' : '') + 'Starting ' + escapeHtml(job.label) + ' sync...</span>';
                    return ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl(job.url), dataType: 'json' }).then(function (result) {
                        overallSuccess = overallSuccess && result.Success;
                        parts.push(result.Success
                            ? job.label + ': ' + result.Total + ' total, ' + result.Skipped + ' skipped, ' + result.Failed + ' failed'
                            : job.label + ' failed: ' + result.Message);
                    });
                });
            });

            chain.then(function () {
                stopDashboardProgressPolling();
                view.querySelector('.dashboardLiveProgress').style.display = 'none';
                btn.disabled = false;
                setPillResult(resultEl, overallSuccess, parts.join(' | '));
                loadDashboard(view);
            }).catch(function () {
                stopDashboardProgressPolling();
                view.querySelector('.dashboardLiveProgress').style.display = 'none';
                btn.disabled = false;
                setPillResult(resultEl, false, 'Sync request failed. Check server logs.');
                loadDashboard(view);
            });
        }).catch(function () {
            btn.disabled = false;
            setPillResult(resultEl, false, 'Failed to load config.');
        });
    }

    function formatTimeAgo(date) {
        var now = new Date();
        var diff = Math.round((now - date) / 1000);
        if (diff < 60) return 'just now';
        if (diff < 3600) return Math.floor(diff / 60) + 'm ago';
        if (diff < 86400) return Math.floor(diff / 3600) + 'h ago';
        return date.toLocaleDateString() + ' ' + date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    }

    function setupCategorySearch(view, inputSelector, listSelector) {
        var input = view.querySelector(inputSelector);
        if (!input) return;
        input.addEventListener('input', function () {
            filterCategoryList(view, listSelector, input.value);
        });
    }

    function filterCategoryList(view, listSelector, value) {
        var filter = value.toLowerCase();
        view.querySelectorAll(listSelector + ' .checkboxContainer').forEach(function (item) {
            item.style.display = item.textContent.toLowerCase().indexOf(filter) >= 0 ? '' : 'none';
        });
    }

    function escapeHtml(text) {
        var div = document.createElement('div');
        div.appendChild(document.createTextNode(text));
        return div.innerHTML;
    }

    // ---- UX helpers ----

    function setPillResult(el, isSuccess, message) {
        var cls = isSuccess ? 'success' : 'error';
        var icon = isSuccess ? '\u2713' : '\u2717';
        el.innerHTML = '<span class="result-pill ' + cls + '">' + icon + '  ' + escapeHtml(message != null ? message : '') + '</span>';
    }


    function updateCategoryCountBadge(view, type) {
        var map = {
            vod:    { badge: '.vodCategoryCountBadge',    checkbox: '.vodCategoryCheckbox' },
            documentary: { badge: '.documentaryCategoryCountBadge', checkbox: '.documentaryCategoryCheckbox' },
            series: { badge: '.seriesCategoryCountBadge', checkbox: '.seriesCategoryCheckbox' },
            docuSeries: { badge: '.docuSeriesCategoryCountBadge', checkbox: '.docuSeriesCategoryCheckbox' }
        };
        var entry = map[type];
        if (!entry) return;
        var badge = view.querySelector(entry.badge);
        if (!badge) return;
        var total    = view.querySelectorAll(entry.checkbox).length;
        var selected = view.querySelectorAll(entry.checkbox + ':checked').length;
        if (total === 0) { badge.style.display = 'none'; return; }
        badge.querySelector('.countSelected').textContent = selected;
        badge.querySelector('.countTotal').textContent    = total;
        badge.style.display = '';
        badge.classList.toggle('zero-selected', selected === 0);
    }

    var _healthPollId = null;

    function startHealthPolling(view) {
        if (_healthPollId) return;
        var doCheck = function () {
            ApiClient.getJSON(ApiClient.getUrl('XC2EMBY/ProviderHealth')).then(function (h) {
                var item = view.querySelector('.healthItemXtream');
                if (!item) { stopHealthPolling(); return; }
                applyProviderHealthDot(item, h);
            }).catch(function () {});
        };
        doCheck();
        _healthPollId = setInterval(doCheck, 120000);
    }

    function stopHealthPolling() {
        if (_healthPollId) { clearInterval(_healthPollId); _healthPollId = null; }
    }

    function applyProviderHealthDot(item, h) {
        var label = item.querySelector('.healthLabel');
        if (!h.LastChecked) {
            setHealthDot(item, 'grey');
            if (label) label.textContent = 'XC2EMBY: Checking...';
            return;
        }
        if (h.IsReachable) {
            setHealthDot(item, 'ok');
            if (label) label.textContent = 'XC2EMBY: Connected';
        } else {
            setHealthDot(item, 'error');
            var failText = h.ConsecutiveFailures > 1 ? ' (' + h.ConsecutiveFailures + ' failures)' : '';
            if (label) label.textContent = 'XC2EMBY: Unreachable' + failText;
        }
    }

    function renderHealthBar(view, config) {
        var xtreamItem      = view.querySelector('.healthItemXtream');
        var syncItem        = view.querySelector('.healthItemLastSync');
        if (!xtreamItem) return;

        // Provider dot — show configured state immediately, then health polling takes over
        var configured = !!(config.BaseUrl && config.Username);
        if (configured) {
            setHealthDot(xtreamItem, 'grey');
            xtreamItem.querySelector('.healthLabel').textContent = 'XC2EMBY: Checking...';
            startHealthPolling(view);
        } else {
            setHealthDot(xtreamItem, 'grey');
            xtreamItem.querySelector('.healthLabel').textContent = 'XC2EMBY: Not configured';
        }

        // Last sync dot — prefer SyncHistoryJson[0].EndTime (updated on every sync),
        // fall back to LastMovieSyncTimestamp (may be Unix epoch int or ISO string).
        var syncLabel = 'Last Sync: Never';
        var syncOk = false;
        var syncDate = null;

        // Primary: SyncHistoryJson[0].EndTime (ISO string, always current)
        try {
            var hist = config.SyncHistoryJson ? JSON.parse(config.SyncHistoryJson) : null;
            if (hist && hist.length > 0) {
                var et = new Date(hist[0].EndTime);
                if (!isNaN(et.getTime())) syncDate = et;
            }
        } catch (e) { /* ignore parse errors */ }

        // Fallback: LastMovieSyncTimestamp (numeric Unix epoch seconds or ISO string)
        if (!syncDate) {
            var lastTs = config.LastMovieSyncTimestamp;
            if (lastTs && /^\d+$/.test(String(lastTs))) {
                var epoch = parseInt(lastTs, 10);
                if (epoch > 0) syncDate = new Date(epoch * 1000);
            } else if (lastTs && String(lastTs).indexOf('0001') !== 0) {
                var parsed = new Date(lastTs);
                if (!isNaN(parsed.getTime())) syncDate = parsed;
            }
        }

        if (syncDate) {
            syncOk = true;
            syncLabel = 'Last Sync: ' + formatTimeAgo(syncDate);
        }
        setHealthDot(syncItem, syncOk ? 'ok' : 'grey');
        syncItem.querySelector('.healthLabel').textContent = syncLabel;
    }

    function setHealthDot(itemEl, status) {
        var dot = itemEl.querySelector('.healthDot');
        if (!dot) return;
        var colours = { ok: '#27ae60', error: '#cc0000', grey: '#888' };
        dot.style.background = colours[status] || colours.grey;
    }

    function updateDashboardEmptyState(view, config) {
        var unconfigured = view.querySelector('.dashboardEmptyStateUnconfigured');
        var noCategories = view.querySelector('.dashboardEmptyStateNoCategories');
        var grid         = view.querySelector('.dashboard-grid');
        if (!unconfigured || !grid) return;

        var isConfigured = !!(config.BaseUrl && config.Username);
        var hasContent   = !!(config.SyncMovies || config.SyncDocumentaries || config.SyncSeries || config.SyncDocuSeries || config.EnableLiveTv);

        if (!isConfigured) {
            unconfigured.style.display = '';
            noCategories.style.display = 'none';
            grid.style.display = 'none';
        } else if (!hasContent) {
            unconfigured.style.display = 'none';
            noCategories.style.display = '';
            grid.style.display = '';
        } else {
            unconfigured.style.display = 'none';
            noCategories.style.display = 'none';
            grid.style.display = '';
        }
    }

    function renderAutoSyncDashboardLine(view, config) {
        var el = view.querySelector('.dashboardAutoSyncLine');
        if (!el) return;
        if (!config.AutoSyncEnabled) {
            el.innerHTML = 'Auto-sync: Off \u00a0\u2014\u00a0<a class="lnkGoToAutoSync" href="#" style="color:inherit; text-decoration:underline;">Enable in Settings</a>';
        } else {
            var summary = '';
            var nextDate = null;
            var now = new Date();

            if (config.AutoSyncMode === 'daily') {
                var parts = (config.AutoSyncDailyTime || '03:00').split(':');
                var hour = parseInt(parts[0], 10) || 3;
                var minute = parseInt(parts[1] || '0', 10) || 0;
                nextDate = new Date(now.getFullYear(), now.getMonth(), now.getDate(), hour, minute, 0, 0);
                if (nextDate <= now) nextDate.setDate(nextDate.getDate() + 1);
                summary = 'Auto-sync: Daily at ' + (config.AutoSyncDailyTime || '03:00');
            } else {
                var interval = Math.max(1, config.AutoSyncIntervalHours || 24);
                summary = 'Auto-sync: Every ' + interval + 'h';

                try {
                    var hist = config.SyncHistoryJson ? JSON.parse(config.SyncHistoryJson) : null;
                    if (hist && hist.length > 0 && hist[0].EndTime) {
                        var parsedHistoryDate = new Date(hist[0].EndTime);
                        if (!isNaN(parsedHistoryDate.getTime())) {
                            nextDate = new Date(parsedHistoryDate.getTime() + interval * 3600000);
                        }
                    }
                } catch (e) { /* ignore parse errors */ }

                if (!nextDate) {
                    var lastTs = config.LastMovieSyncTimestamp;
                    if (lastTs) {
                        var lastDate = typeof lastTs === 'number' ? new Date(lastTs * 1000) : new Date(lastTs);
                        if (!isNaN(lastDate.getTime())) {
                            nextDate = new Date(lastDate.getTime() + interval * 3600000);
                        }
                    }
                }
            }

            if (nextDate) {
                var diff = nextDate - now;
                if (diff > 0) {
                    var h = Math.floor(diff / 3600000);
                    var m = Math.floor((diff % 3600000) / 60000);
                    summary += ' \u2014 next run in ' + (h > 0 ? h + 'h ' : '') + m + 'm';
                } else {
                    summary += ' \u2014 overdue';
                }
            }

            el.textContent = summary;
        }
        var link = el.querySelector('.lnkGoToAutoSync');
        if (link) {
            link.addEventListener('click', function (e) {
                e.preventDefault();
                switchTab(view, 'generic');
            });
        }
    }

    function updateSyncCTAEmphasis(view, hasHistory) {
        var btn  = view.querySelector('.btnDashboardSyncAll');
        var hint = view.querySelector('.syncNoCTAHint');
        if (!btn) return;
        if (!hasHistory) {
            btn.classList.add('block');
            if (hint) hint.style.display = '';
        } else {
            btn.classList.remove('block');
            if (hint) hint.style.display = 'none';
        }
    }

    function initFolderModeCards(view, type) {
        var ui = folderUi(type);
        var container = view.querySelector(ui.cards);
        var select    = view.querySelector(ui.select);
        if (!container || !select) return;

        var cards = container.querySelectorAll('.folder-mode-card');

        function activateCard(val) {
            for (var i = 0; i < cards.length; i++) {
                cards[i].classList.toggle('active', cards[i].getAttribute('data-mode') === val);
            }
        }

        for (var i = 0; i < cards.length; i++) {
            (function (card) {
                card.addEventListener('click', function () {
                    select.value = card.getAttribute('data-mode');
                    activateCard(select.value);
                    var evt;
                    if (typeof Event === 'function') {
                        evt = new Event('change', { bubbles: true });
                    } else {
                        evt = document.createEvent('Event');
                        evt.initEvent('change', true, true);
                    }
                    select.dispatchEvent(evt);
                });
            })(cards[i]);
        }

        activateCard(select.value);
    }

    function syncFolderModeCards(view, type) {
        var ui = folderUi(type);
        var container = view.querySelector(ui.cards);
        var select    = view.querySelector(ui.select);
        if (!container || !select) return;
        var val   = select.value;
        var cards = container.querySelectorAll('.folder-mode-card');
        for (var i = 0; i < cards.length; i++) {
            cards[i].classList.toggle('active', cards[i].getAttribute('data-mode') === val);
        }
    }

    function updateLiveRoutingControls(view) {
        var ts = view.querySelector('.selOutputFormat').value === 'ts';
        var relay = view.querySelector('.chkSharedLiveTvRelay');
        var direct = view.querySelector('.chkLiveTvDirectPlay');
        var fallback = view.querySelector('.chkAdaptiveHlsFallback');
        var shared = ts && relay.checked;
        relay.disabled = !ts;
        direct.disabled = shared;
        fallback.disabled = shared || !ts;
        view.querySelector('.txtAdaptiveHlsOverrideMinutes').disabled = fallback.disabled || !fallback.checked;
        var message = shared
            ? 'MPEG-TS · Shared Relay: same-channel viewers share one provider connection through Emby. Provider Direct Play and automatic HLS fallback are inactive.'
            : (ts ? 'MPEG-TS' : 'HLS') + (direct.checked
                ? ' · Compatible clients may play directly from the provider. Provider connections are not guaranteed to be shared.'
                : ' · Playback goes through Emby. Shared playback across client types is not guaranteed.');
        if (!fallback.disabled && fallback.checked) message += ' Adaptive HLS fallback is enabled.';
        view.querySelector('.liveRoutingSummary').textContent = message;
    }

    return View;
});
