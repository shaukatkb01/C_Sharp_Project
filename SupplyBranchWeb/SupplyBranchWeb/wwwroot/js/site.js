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

    // ---------- Top navigation ----------
    var navSearch = document.getElementById('navSearch');
    var navSearchBox = document.getElementById('topNavSearch');
    var navSearchToggle = document.getElementById('topNavSearchToggle');
    var navMobileToggle = document.getElementById('topNavMobileToggle');
    var topNavigation = document.getElementById('topNavigation');

    function closeNavigationDropdowns() {
        document.querySelectorAll('.top-nav-dropdown.open').forEach(function (dropdown) {
            dropdown.classList.remove('open');
            var trigger = dropdown.querySelector('.top-nav-trigger');
            if (trigger) trigger.setAttribute('aria-expanded', 'false');
        });
    }

    document.querySelectorAll('.top-nav-dropdown').forEach(function (dropdown) {
        var trigger = dropdown.querySelector('.top-nav-trigger');
        if (!trigger) return;

        trigger.addEventListener('click', function (event) {
            event.stopPropagation();
            var shouldOpen = !dropdown.classList.contains('open');
            closeNavigationDropdowns();
            dropdown.classList.toggle('open', shouldOpen);
            trigger.setAttribute('aria-expanded', String(shouldOpen));
        });
    });

    document.addEventListener('click', function () {
        closeNavigationDropdowns();
    });

    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape') {
            var openDropdown = document.querySelector('.top-nav-dropdown.open');
            closeNavigationDropdowns();
            if (openDropdown) {
                var trigger = openDropdown.querySelector('.top-nav-trigger');
                if (trigger) trigger.focus();
            }
            if (navSearchBox) navSearchBox.classList.remove('open');
            if (navSearchToggle) navSearchToggle.setAttribute('aria-expanded', 'false');
            if (topNavigation) topNavigation.classList.remove('open');
            if (navMobileToggle) navMobileToggle.setAttribute('aria-expanded', 'false');
        }
    });

    if (navMobileToggle && topNavigation) {
        navMobileToggle.addEventListener('click', function () {
            var isOpen = topNavigation.classList.toggle('open');
            navMobileToggle.setAttribute('aria-expanded', String(isOpen));
        });
    }

    if (navSearchToggle && navSearchBox) {
        navSearchToggle.addEventListener('click', function () {
            var isOpen = navSearchBox.classList.toggle('open');
            navSearchToggle.setAttribute('aria-expanded', String(isOpen));
            if (isOpen && navSearch) {
                navSearch.focus();
                navSearch.select();
            }
        });
    }

    if (navSearch) {
        function filterTopNavigation() {
            var query = navSearch.value.trim().toLowerCase();
            document.querySelectorAll('.top-nav-menu-item').forEach(function (item) {
                var text = item.textContent.trim().toLowerCase();
                item.style.display = query === '' || text.indexOf(query) >= 0 ? '' : 'none';
            });

            document.querySelectorAll('[data-nav-group]').forEach(function (group) {
                var anyVisible = Array.prototype.some.call(group.querySelectorAll('.top-nav-menu-item'), function (item) {
                    return item.style.display !== 'none';
                });
                group.style.display = anyVisible ? '' : 'none';
            });

            if (query) {
                document.querySelectorAll('.top-nav-dropdown').forEach(function (dropdown) {
                    var visibleItem = Array.prototype.some.call(dropdown.querySelectorAll('.top-nav-menu-item'), function (item) {
                        return item.style.display !== 'none';
                    });
                    dropdown.classList.toggle('open', visibleItem);
                });
            }
        }

        navSearch.addEventListener('input', filterTopNavigation);
        navSearch.addEventListener('keydown', function (event) {
            if (event.key === 'Escape') {
                navSearch.value = '';
                filterTopNavigation();
                navSearch.blur();
                if (navSearchBox) navSearchBox.classList.remove('open');
                if (navSearchToggle) navSearchToggle.setAttribute('aria-expanded', 'false');
            }
        });
    }

    // ---------- Global shortcuts ----------
    document.addEventListener('keydown', function (event) {
        if (!event.ctrlKey || event.altKey) return;

        var key = (event.key || '').toLowerCase();

        if (key === 'k' && navSearch && navSearchBox) {
            event.preventDefault();
            navSearchBox.classList.add('open');
            if (navSearchToggle) navSearchToggle.setAttribute('aria-expanded', 'true');
            navSearch.focus();
            navSearch.select();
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
    // Delegated in the capture phase so it also covers forms swapped in by HTMX and
    // runs before HTMX's own submit listener (cancelled confirms stop the request).
    document.addEventListener('submit', function (event) {
        var form = event.target;
        if (!form || form.tagName !== 'FORM') return;
        var message = form.getAttribute('data-confirm');
        if (!message) return;
        if (!window.confirm(message)) {
            event.preventDefault();
            event.stopImmediatePropagation();
        }
    }, true);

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
