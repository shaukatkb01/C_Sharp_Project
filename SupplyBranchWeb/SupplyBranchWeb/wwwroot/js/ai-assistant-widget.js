(function () {
    'use strict';

    // Floating AI Assistant launcher shown on every authenticated app page (via _Layout).
    // - Click the launcher to open/close the floating assistant panel (iframe of /AIChat?embed=1).
    // - Drag the launcher or the panel header to move it. Positions are remembered per browser in
    //   localStorage and are always clamped inside the visible viewport.
    // - Keyboard: when the launcher is focused, arrow keys move it (Shift = larger steps).
    // - The iframe is loaded lazily on first open. This script stores no chat data and posts nothing.
    var root = document.getElementById('aiFabRoot');
    if (!root) return;

    var launcher = document.getElementById('aiFabLauncher');
    var panel = document.getElementById('aiFabPanel');
    var frame = document.getElementById('aiFabFrame');
    var loading = document.getElementById('aiFabLoading');
    var closeBtn = document.getElementById('aiFabClose');
    var dragHandle = document.getElementById('aiFabDragHandle');
    if (!launcher || !panel || !frame || !dragHandle) return;

    var FAB_POS_KEY = 'sb-ai-fab-pos';
    var PANEL_POS_KEY = 'sb-ai-panel-pos';
    var DRAG_THRESHOLD = 6;
    var EDGE = 8;
    var MOBILE_BREAKPOINT = 640;

    var embedUrl = root.getAttribute('data-embed-url') || '/AIChat?embed=1';
    var frameLoaded = false;
    var suppressClickUntil = 0;

    function viewportSize() {
        return {
            w: window.innerWidth || document.documentElement.clientWidth || 0,
            h: window.innerHeight || document.documentElement.clientHeight || 0
        };
    }

    function isMobile() {
        return viewportSize().w <= MOBILE_BREAKPOINT;
    }

    function clamp(value, min, max) {
        return Math.max(min, Math.min(max, value));
    }

    function readStoredPosition(key) {
        try {
            var raw = localStorage.getItem(key);
            if (!raw) return null;
            var parsed = JSON.parse(raw);
            if (!parsed || typeof parsed.x !== 'number' || typeof parsed.y !== 'number') return null;
            if (!isFinite(parsed.x) || !isFinite(parsed.y)) return null;
            return parsed;
        } catch (e) {
            return null;
        }
    }

    function storePosition(key, x, y) {
        try {
            localStorage.setItem(key, JSON.stringify({ x: Math.round(x), y: Math.round(y) }));
        } catch (e) { }
    }

    function moveTo(el, x, y) {
        var vp = viewportSize();
        var rect = el.getBoundingClientRect();
        var width = rect.width || 0;
        var height = rect.height || 0;
        var maxX = Math.max(EDGE, vp.w - width - EDGE);
        var maxY = Math.max(EDGE, vp.h - height - EDGE);
        var left = Math.round(clamp(x, EDGE, maxX));
        var top = Math.round(clamp(y, EDGE, maxY));
        el.style.left = left + 'px';
        el.style.top = top + 'px';
        el.style.right = 'auto';
        el.style.bottom = 'auto';
        return { x: left, y: top };
    }

    function currentPosition(el) {
        var rect = el.getBoundingClientRect();
        return { x: rect.left, y: rect.top };
    }

    function hasCustomPosition(el) {
        return el.style.left !== '' && el.style.left !== 'auto';
    }

    // ---------- Drag handling (mouse, touch and pen through Pointer Events) ----------
    function wireDrag(handle, target, posKey) {
        var state = null;
        var last = null;

        handle.addEventListener('pointerdown', function (event) {
            if (event.pointerType === 'mouse' && event.button !== 0) return;
            // On small screens the panel fills the viewport (no free dragging).
            if (target === panel && isMobile()) return;

            // Header buttons / links keep their normal click behaviour.
            var interactive = event.target && event.target.closest ? event.target.closest('a, button') : null;
            if (interactive && interactive !== handle) return;

            var rect = target.getBoundingClientRect();
            state = {
                pointerId: event.pointerId,
                startX: event.clientX,
                startY: event.clientY,
                offsetX: event.clientX - rect.left,
                offsetY: event.clientY - rect.top,
                moved: false
            };
            last = { x: rect.left, y: rect.top };
            try { handle.setPointerCapture(event.pointerId); } catch (e) { }
        });

        handle.addEventListener('pointermove', function (event) {
            if (!state || event.pointerId !== state.pointerId) return;

            var dx = event.clientX - state.startX;
            var dy = event.clientY - state.startY;
            if (!state.moved) {
                if ((dx * dx) + (dy * dy) < DRAG_THRESHOLD * DRAG_THRESHOLD) return;
                state.moved = true;
                target.classList.add('dragging');
            }

            if (event.cancelable) event.preventDefault();
            last = moveTo(target, event.clientX - state.offsetX, event.clientY - state.offsetY);
        });

        function endDrag(event) {
            if (!state || event.pointerId !== state.pointerId) return;
            var moved = state.moved;
            state = null;
            try { handle.releasePointerCapture(event.pointerId); } catch (e) { }
            target.classList.remove('dragging');
            if (moved) {
                suppressClickUntil = Date.now() + 400;
                storePosition(posKey, last.x, last.y);
            }
        }

        handle.addEventListener('pointerup', endDrag);
        handle.addEventListener('pointercancel', endDrag);
    }

    // ---------- Floating assistant panel ----------
    function ensureFrameLoaded() {
        if (frameLoaded) return;
        frameLoaded = true;
        if (loading) loading.hidden = false;
        frame.src = embedUrl;
    }

    frame.addEventListener('load', function () {
        if (loading) loading.hidden = true;
    });

    function defaultPanelPosition() {
        var vp = viewportSize();
        var fab = launcher.getBoundingClientRect();
        var width = panel.offsetWidth || 420;
        var height = panel.offsetHeight || 620;
        var fabCenter = fab.left + (fab.width / 2);
        var left = fabCenter > (vp.w / 2) ? fab.right - width : fab.left;
        var top = fab.top - height - 14;
        if (top < EDGE) top = fab.bottom + 14;
        return { x: left, y: top };
    }

    function placePanel() {
        if (isMobile()) return;
        var saved = readStoredPosition(PANEL_POS_KEY);
        var pos = saved || defaultPanelPosition();
        moveTo(panel, pos.x, pos.y);
    }

    function openPanel() {
        ensureFrameLoaded();
        panel.hidden = false;
        panel.classList.add('open');
        launcher.classList.add('active');
        launcher.setAttribute('aria-expanded', 'true');
        placePanel();
    }

    function closePanel(returnFocus) {
        panel.hidden = true;
        panel.classList.remove('open');
        launcher.classList.remove('active');
        launcher.setAttribute('aria-expanded', 'false');
        if (returnFocus) launcher.focus();
    }

    function togglePanel() {
        if (panel.hidden) openPanel();
        else closePanel(false);
    }

    // ---------- Wiring ----------
    wireDrag(launcher, launcher, FAB_POS_KEY);
    wireDrag(dragHandle, panel, PANEL_POS_KEY);

    launcher.addEventListener('click', function (event) {
        if (Date.now() < suppressClickUntil) {
            event.preventDefault();
            event.stopPropagation();
            suppressClickUntil = 0;
            return;
        }
        togglePanel();
    });

    launcher.addEventListener('keydown', function (event) {
        var step = event.shiftKey ? 48 : 16;
        var dx = 0;
        var dy = 0;
        if (event.key === 'ArrowLeft') dx = -step;
        else if (event.key === 'ArrowRight') dx = step;
        else if (event.key === 'ArrowUp') dy = -step;
        else if (event.key === 'ArrowDown') dy = step;
        else return;

        event.preventDefault();
        var pos = currentPosition(launcher);
        var next = moveTo(launcher, pos.x + dx, pos.y + dy);
        storePosition(FAB_POS_KEY, next.x, next.y);
    });

    if (closeBtn) {
        closeBtn.addEventListener('click', function () {
            closePanel(true);
        });
    }

    document.addEventListener('keydown', function (event) {
        if (event.key !== 'Escape' || panel.hidden) return;
        var active = document.activeElement;
        if (active === launcher || panel.contains(active)) {
            closePanel(true);
        }
    });

    window.addEventListener('resize', function () {
        if (hasCustomPosition(launcher)) {
            var p = currentPosition(launcher);
            var clamped = moveTo(launcher, p.x, p.y);
            storePosition(FAB_POS_KEY, clamped.x, clamped.y);
        }
        if (!panel.hidden && !isMobile() && hasCustomPosition(panel)) {
            var pp = currentPosition(panel);
            var cp = moveTo(panel, pp.x, pp.y);
            storePosition(PANEL_POS_KEY, cp.x, cp.y);
        }
    });

    // Restore the last launcher position (clamped so it is always reachable).
    var savedFab = readStoredPosition(FAB_POS_KEY);
    if (savedFab) moveTo(launcher, savedFab.x, savedFab.y);

    // Keep exposed for the embed link (not required, but avoids unused-var lint warnings).
    root.setAttribute('data-ready', '1');
})();
