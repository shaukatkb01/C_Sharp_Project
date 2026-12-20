(function () {
    'use strict';

    // ---------- Theme ----------
    function applyTheme(theme) {
        document.body.classList.toggle('light', theme === 'light');
    }

    var savedTheme = 'dark';
    try { savedTheme = localStorage.getItem('sb-theme') || 'dark'; } catch (e) { }
    applyTheme(savedTheme);

    // Apply pending classes as early as possible (avoids a flash).
    if (document.documentElement.classList.contains('theme-light-pending')) {
        applyTheme('light');
    }

    var themeToggle = document.getElementById('themeToggle');
    if (themeToggle) {
        themeToggle.addEventListener('click', function () {
            var next = document.body.classList.contains('light') ? 'dark' : 'light';
            applyTheme(next);
            try { localStorage.setItem('sb-theme', next); } catch (e) { }
        });
    }

    // ---------- Sidebar ----------
    var shell = document.getElementById('appShell');
    var sidebarToggle = document.getElementById('sidebarToggle');
    var navSearch = document.getElementById('navSearch');

    function setCollapsed(collapsed) {
        if (!shell) return;
        shell.classList.toggle('collapsed', collapsed);
        try { localStorage.setItem('sb-sidebar', collapsed ? 'collapsed' : 'expanded'); } catch (e) { }
    }

    if (shell && document.documentElement.classList.contains('sidebar-collapsed-pending')) {
        shell.classList.add('collapsed');
    }

    if (sidebarToggle) {
        sidebarToggle.addEventListener('click', function () {
            if (window.innerWidth <= 900) {
                shell.classList.toggle('mobile-open');
            } else {
                setCollapsed(!shell.classList.contains('collapsed'));
            }
        });
    }

    // ---------- Sidebar search (Ctrl+K) ----------
    if (navSearch) {
        navSearch.addEventListener('input', function () {
            var query = navSearch.value.trim().toLowerCase();

            document.querySelectorAll('[data-nav-section]').forEach(function (section) {
                var visible = 0;

                section.querySelectorAll('.nav-item').forEach(function (item) {
                    var text = item.getAttribute('data-nav-text') || '';
                    var show = query === '' || text.indexOf(query) >= 0;
                    item.style.display = show ? '' : 'none';
                    if (show) visible++;
                });

                section.style.display = visible > 0 ? '' : 'none';
            });
        });

        navSearch.addEventListener('keydown', function (event) {
            if (event.key === 'Escape') {
                navSearch.value = '';
                navSearch.dispatchEvent(new Event('input'));
                navSearch.blur();
            }
        });
    }

    // ---------- Global shortcuts ----------
    document.addEventListener('keydown', function (event) {
        if (!event.ctrlKey || event.altKey) return;

        var key = (event.key || '').toLowerCase();

        if (key === 'k' && navSearch) {
            event.preventDefault();
            if (shell && shell.classList.contains('collapsed')) {
                setCollapsed(false);
            }
            navSearch.focus();
            navSearch.select();
        }

        if (key === 'b' && shell) {
            event.preventDefault();
            setCollapsed(!shell.classList.contains('collapsed'));
        }
    });

    // ---------- Toasts ----------
    function wireToast(toast) {
        if (!toast || toast.dataset.wired) return;
        toast.dataset.wired = '1';

        var stack = document.getElementById('toastStack');
        if (stack && !toast.closest('.toast-stack')) {
            stack.appendChild(toast);
        }

        setTimeout(function () {
            toast.style.transition = 'opacity .25s ease, transform .25s ease';
            toast.style.opacity = '0';
            toast.style.transform = 'translateY(6px)';
            setTimeout(function () { toast.remove(); }, 300);
        }, 4200);

        toast.addEventListener('click', function () { toast.remove(); });
    }

    document.querySelectorAll('[data-toast]').forEach(wireToast);

    window.showToast = function (message, type) {
        var stack = document.getElementById('toastStack');
        if (!stack) return;

        var toast = document.createElement('div');
        toast.className = 'toast ' + (type || 'success');
        toast.textContent = message;
        stack.appendChild(toast);
        wireToast(toast);
    };

    // ---------- Delete confirmation ----------
    document.querySelectorAll('form[data-confirm]').forEach(function (form) {
        form.addEventListener('submit', function (event) {
            var message = form.getAttribute('data-confirm') || 'Are you sure?';
            if (!window.confirm(message)) {
                event.preventDefault();
            }
        });
    });

    // ---------- Auto-submit filter selects ----------
    document.querySelectorAll('[data-autosubmit]').forEach(function (element) {
        element.addEventListener('change', function () {
            var form = element.closest('form');
            if (form) form.submit();
        });
    });

    // ---------- Mirrored table scrollbars ----------
    document.querySelectorAll('.table-wrap[data-top-scroll]').forEach(function (tableWrap) {
        var table = tableWrap.querySelector('table');
        if (!table) return;

        var topScroll = document.createElement('div');
        topScroll.className = 'table-scroll-top';
        topScroll.setAttribute('tabindex', '0');
        topScroll.setAttribute('aria-label', 'Scroll table horizontally');

        var spacer = document.createElement('div');
        spacer.className = 'table-scroll-top-spacer';
        topScroll.appendChild(spacer);
        tableWrap.parentNode.insertBefore(topScroll, tableWrap);

        function updateTopScroll() {
            spacer.style.width = tableWrap.scrollWidth + 'px';
            topScroll.style.display = tableWrap.scrollWidth > tableWrap.clientWidth ? '' : 'none';
            topScroll.scrollLeft = tableWrap.scrollLeft;
        }

        topScroll.addEventListener('scroll', function () {
            tableWrap.scrollLeft = topScroll.scrollLeft;
        });
        tableWrap.addEventListener('scroll', function () {
            topScroll.scrollLeft = tableWrap.scrollLeft;
        });
        window.addEventListener('resize', updateTopScroll);
        updateTopScroll();
    });

    // ---------- Server backup folder picker ----------
    var folderPicker = document.getElementById('backupFolderPicker');
    if (folderPicker) {
        var folderCurrent = folderPicker.querySelector('[data-folder-current]');
        var folderList = folderPicker.querySelector('[data-folder-list]');
        var folderError = folderPicker.querySelector('[data-folder-error]');
        var folderUp = folderPicker.querySelector('[data-folder-up]');
        var selectedFolderInput = null;
        var currentFolderPath = '';
        var parentFolderPath = null;
        var browseUrl = '';

        function closeFolderPicker() {
            folderPicker.hidden = true;
        }

        async function loadFolders(path) {
            folderError.textContent = '';
            folderList.replaceChildren();
            folderCurrent.textContent = path || 'Loading...';
            folderUp.disabled = true;

            try {
                var url = new URL(browseUrl, window.location.origin);
                if (path) url.searchParams.set('path', path);
                var response = await fetch(url, { headers: { 'Accept': 'application/json' } });
                var result = await response.json();
                if (!response.ok) throw new Error(result.error || 'Could not load server folders.');

                currentFolderPath = result.current;
                parentFolderPath = result.parent;
                folderCurrent.textContent = result.current;
                folderUp.disabled = !result.parent;

                if (result.folders.length === 0) {
                    var empty = document.createElement('p');
                    empty.className = 'muted';
                    empty.textContent = 'No subfolders here.';
                    folderList.appendChild(empty);
                }

                result.folders.forEach(function (folder) {
                    var item = document.createElement('button');
                    item.type = 'button';
                    item.className = 'folder-picker-item';
                    item.textContent = folder.name;
                    item.addEventListener('click', function () { loadFolders(folder.path); });
                    folderList.appendChild(item);
                });
            } catch (error) {
                folderError.textContent = error.message || 'Could not load server folders.';
                folderCurrent.textContent = path || '';
            }
        }

        document.querySelectorAll('[data-folder-picker]').forEach(function (button) {
            button.addEventListener('click', function () {
                selectedFolderInput = document.getElementById(button.dataset.folderTarget);
                browseUrl = button.dataset.folderUrl;
                folderPicker.hidden = false;
                loadFolders('');
            });
        });

        folderPicker.querySelectorAll('[data-folder-close]').forEach(function (button) {
            button.addEventListener('click', closeFolderPicker);
        });
        folderPicker.addEventListener('click', function (event) {
            if (event.target === folderPicker) closeFolderPicker();
        });
        folderUp.addEventListener('click', function () {
            if (parentFolderPath) loadFolders(parentFolderPath);
        });
        folderPicker.querySelector('[data-folder-select]').addEventListener('click', function () {
            if (selectedFolderInput) {
                selectedFolderInput.value = currentFolderPath;
                var displayInput = document.querySelector('[data-folder-display-for="' + selectedFolderInput.id + '"]');
                if (displayInput) displayInput.value = currentFolderPath;
            }
            closeFolderPicker();
        });
        document.addEventListener('keydown', function (event) {
            if (event.key === 'Escape' && !folderPicker.hidden) closeFolderPicker();
        });
    }

    // ---------- Numeric helpers ----------
    window.toNumber = function (value) {
        var n = parseInt(value, 10);
        return isNaN(n) ? 0 : n;
    };
})();
