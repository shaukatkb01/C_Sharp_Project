/* ==========================================================================
   Supply Branch - UI motion layer (vanilla JS, no dependencies, no server calls)
   --------------------------------------------------------------------------
   Pairs with wwwroot/css/motion.css. Loaded after site.js on every layout.

   Progressive enhancement only:
     - Nothing here is needed for a form, link, draft confirm or chat message to work.
     - Forms are never blocked or altered: progress/skeleton feedback only runs after
       the browser has decided to navigate (defaultPrevented === false).
     - prefers-reduced-motion: reduce  -> skip pointer motion effects and animation CSS.
     - Any element / subtree can opt out with data-motion="off".

   Effects: Search Expand, Skeleton Handoff, Tab Pill Glide, Toggle Squash,
   Origin-Aware Menu, Magnetic Button, Button to Progress, Velocity Tilt,
   Hold to Confirm, Liquid Heart.
   ========================================================================== */
(function () {
    'use strict';

    if (window.__sbMotionLoaded) return;
    window.__sbMotionLoaded = true;

    var mqReduce = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
    var mqFine = window.matchMedia ? window.matchMedia('(hover: hover) and (pointer: fine)') : null;

    var PRESSABLE_SELECTOR = '.btn:not(.btn-link):not([data-hold-confirm]), .icon-btn, .top-nav-trigger, .dashboard-metric-toggle button, .ai-chat-chip, .ai-fab-head-btn, [role="switch"], input[type="checkbox"]';
    var MAGNETIC_SELECTOR = '.btn:not(.btn-link):not([data-hold-confirm]), .ai-fab-head-btn';
    var PILL_SELECTOR = '.dashboard-metric-toggle, .nav-pills, .nav-tabs, [role="tablist"]';
    var ORIGIN_SELECTOR = '.top-nav-dropdown, .dropdown';
    var TILT_SELECTOR = '.stat-card, .card';
    var HEART_PATH = 'M16 27.2C16 27.2 3 19.6 3 10.4 3 5.9 6.4 3 10.2 3c2.6 0 4.8 1.5 5.8 3.8C17 4.5 19.2 3 21.8 3 25.6 3 29 5.9 29 10.4 29 19.6 16 27.2 16 27.2Z';
    var PROGRESS_RESET_MS = 8000;

    function now() {
        return (window.performance && window.performance.now) ? window.performance.now() : Date.now();
    }

    function motionAllowed() {
        return !(mqReduce && mqReduce.matches);
    }

    function finePointer() {
        return motionAllowed() && !!(mqFine && mqFine.matches);
    }

    function clamp(value, min, max) {
        return Math.max(min, Math.min(max, value));
    }

    function each(list, fn) {
        Array.prototype.forEach.call(list || [], fn);
    }

    function isElement(node) {
        return !!(node && node.nodeType === 1);
    }

    function onReady(fn) {
        if (document.readyState === 'loading') {
            document.addEventListener('DOMContentLoaded', fn);
        } else {
            fn();
        }
    }

    function make(tag, className) {
        var el = document.createElement(tag);
        if (className) el.className = className;
        return el;
    }

    function isOptedOut(el) {
        return !!(el && el.closest && el.closest('[data-motion="off"]'));
    }

    function isTextInputPointer(e) {
        return !!(e && e.pointerType && e.pointerType !== 'mouse' && e.pointerType !== 'pen');
    }

    /* ======================================================================
       1. Search Expand
       ====================================================================== */
    function isSearchField(el) {
        if (!el || el.tagName !== 'INPUT') return false;
        var type = (el.getAttribute('type') || 'text').toLowerCase();
        if (type !== 'text' && type !== 'search') return false;
        if (el.closest('.ai-chat-composer') || isOptedOut(el)) return false;
        if (el.readOnly || el.disabled) return false;
        if (type === 'search') return true;
        if (el.id === 'navSearch') return true;
        var hint = ((el.getAttribute('placeholder') || '') + ' ' + (el.id || '') + ' ' + (el.getAttribute('name') || '')).toLowerCase();
        return /(search|filter|find|lookup)/.test(hint) || /^q$/.test((el.getAttribute('name') || '').toLowerCase());
    }

    function enhanceSearchField(el) {
        if (!isSearchField(el) || el.classList.contains('sb-search-field')) return;
        el.classList.add('sb-search-field');
        if (!el.closest('.field') && el.id !== 'navSearch') el.classList.add('sb-search-solo');
        var host = el.closest('.field');
        if (host) host.classList.add('sb-search-host');
        el.addEventListener('focus', function () {
            el.classList.add('sb-search-open');
            if (host) host.classList.add('sb-search-open');
        });
        el.addEventListener('blur', function () {
            el.classList.remove('sb-search-open');
            if (host) host.classList.remove('sb-search-open');
        });
    }

    /* ======================================================================
       2. Skeleton Handoff
       ====================================================================== */
    var navTimer = 0;
    var navFallback = 0;
    var navOverlay = null;
    var navHost = null;
    var navPending = false;

    function buildNavSkeleton() {
        var overlay = make('div', 'sb-nav-skeleton');
        overlay.setAttribute('aria-hidden', 'true');
        overlay.appendChild(make('span', 'sb-sk-line sb-sk-title'));
        overlay.appendChild(make('span', 'sb-sk-line sb-sk-toolbar'));
        var stats = make('div', 'sb-sk-stats');
        for (var s = 0; s < 4; s++) {
            var card = make('div', 'sb-sk-card');
            card.appendChild(make('span', 'sb-sk-line'));
            card.appendChild(make('span', 'sb-sk-line'));
            card.appendChild(make('span', 'sb-sk-line'));
            stats.appendChild(card);
        }
        overlay.appendChild(stats);
        var panel = make('div', 'sb-sk-panel');
        for (var i = 0; i < 7; i++) panel.appendChild(make('span', 'sb-sk-line'));
        overlay.appendChild(panel);
        return overlay;
    }

    function hideNavSkeleton() {
        if (navTimer) { clearTimeout(navTimer); navTimer = 0; }
        if (navFallback) { clearTimeout(navFallback); navFallback = 0; }
        if (navOverlay && navOverlay.parentNode) navOverlay.parentNode.removeChild(navOverlay);
        if (navHost) navHost.classList.remove('sb-nav-host');
        navOverlay = null;
        navHost = null;
        navPending = false;
        document.documentElement.classList.remove('sb-navigating');
    }

    function showNavSkeleton() {
        if (!motionAllowed() || navOverlay || !document.body) return;
        var host = document.querySelector('.page') || document.querySelector('.auth-wrap') || document.body;
        if (!host) return;
        host.classList.add('sb-nav-host');
        navHost = host;
        navOverlay = buildNavSkeleton();
        host.appendChild(navOverlay);
        document.documentElement.classList.add('sb-navigating');
        navFallback = setTimeout(hideNavSkeleton, 6000);
    }

    function scheduleNavSkeleton() {
        if (!motionAllowed() || navTimer || navOverlay || navPending) return;
        navPending = true;
        navTimer = setTimeout(function () {
            navTimer = 0;
            if (navPending) showNavSkeleton();
        }, 140);
    }

    function cancelNavSkeleton() {
        navPending = false;
        if (navTimer) { clearTimeout(navTimer); navTimer = 0; }
    }

    function processTypingRow(row) {
        var bubble = row.querySelector('.ai-chat-bubble-typing');
        if (!bubble || bubble.getAttribute('data-sb-skeleton') === '1') return;
        bubble.setAttribute('data-sb-skeleton', '1');
        if (!motionAllowed()) return; // keep the plain "Thinking..." text
        bubble.classList.add('sb-skeleton-active');
        var lines = make('span', 'sb-skeleton-lines');
        lines.setAttribute('aria-hidden', 'true');
        for (var i = 0; i < 3; i++) lines.appendChild(document.createElement('i'));
        bubble.appendChild(lines);
    }

    /* ======================================================================
       3. Tab Pill Glide
       ====================================================================== */
    function initPillGroup(group) {
        if (!group || group.getAttribute('data-sb-pill') === '1') return;
        group.setAttribute('data-sb-pill', '1');
        group.classList.add('sb-pill-group');

        var pill = make('span', 'sb-pill-glide');
        pill.setAttribute('aria-hidden', 'true');
        group.insertBefore(pill, group.firstChild);

        var raf = 0;
        var placed = false;

        function activeButton() {
            if (group.classList.contains('dashboard-metric-toggle')) {
                return group.querySelector('button.active, button[aria-pressed="true"]');
            }
            return group.querySelector('.active, [aria-selected="true"], [aria-pressed="true"]');
        }

        function place() {
            raf = 0;
            var active = activeButton();
            if (!active) { pill.style.opacity = '0'; return; }
            var gr = group.getBoundingClientRect();
            var br = active.getBoundingClientRect();
            if (gr.width < 1 || br.width < 1) { pill.style.opacity = '0'; return; }
            var x = br.left - gr.left - group.clientLeft;
            var y = br.top - gr.top - group.clientTop;
            pill.style.width = br.width + 'px';
            pill.style.height = br.height + 'px';
            pill.style.transform = 'translate3d(' + x.toFixed(2) + 'px,' + y.toFixed(2) + 'px,0)';
            pill.style.opacity = '1';
            if (!placed) {
                placed = true;
                // Transition is enabled only after the pill has been placed once,
                // so it does not fly in from 0,0 on first paint.
                void pill.offsetWidth;
                group.classList.add('sb-pill-ready');
            }
        }

        function schedule() {
            if (!raf) raf = requestAnimationFrame(place);
        }

        group.addEventListener('click', function () {
            schedule();
            setTimeout(schedule, 40);
        });
        if (window.MutationObserver) {
            new MutationObserver(schedule).observe(group, {
                subtree: true,
                attributes: true,
                attributeFilter: ['class', 'aria-pressed', 'aria-selected']
            });
        }
        if (window.ResizeObserver) {
            new ResizeObserver(schedule).observe(group);
        } else {
            window.addEventListener('resize', schedule);
        }
        window.addEventListener('load', schedule);
        if (document.fonts && document.fonts.ready && document.fonts.ready.then) {
            document.fonts.ready.then(schedule).catch(function () { });
        }
        schedule();
    }

    /* ======================================================================
       4. Toggle Squash + 6. Magnetic Button
       ====================================================================== */
    function initMagnetic(el) {
        if (!el || el.getAttribute('data-sb-magnetic') === '1') return;
        el.setAttribute('data-sb-magnetic', '1');
        el.classList.add('sb-magnetic');

        var raf = 0;
        var tx = 0;
        var ty = 0;

        function apply() {
            raf = 0;
            el.style.setProperty('--sb-mx', tx.toFixed(2) + 'px');
            el.style.setProperty('--sb-my', ty.toFixed(2) + 'px');
        }

        function schedule() {
            if (!raf) raf = requestAnimationFrame(apply);
        }

        el.addEventListener('pointermove', function (e) {
            if (!finePointer() || isTextInputPointer(e) || el.disabled) return;
            var r = el.getBoundingClientRect();
            if (r.width < 1 || r.height < 1) return;
            var dx = (e.clientX - (r.left + r.width / 2)) / (r.width / 2);
            var dy = (e.clientY - (r.top + r.height / 2)) / (r.height / 2);
            tx = clamp(dx, -1, 1) * 7;
            ty = clamp(dy, -1, 1) * 4;
            schedule();
        });

        function reset() {
            tx = 0;
            ty = 0;
            schedule();
        }

        el.addEventListener('pointerleave', reset);
        el.addEventListener('pointercancel', reset);
        el.addEventListener('blur', reset);
    }

    function enhancePressable(el) {
        if (!isElement(el) || !el.matches || !el.matches(PRESSABLE_SELECTOR)) return;
        if (el.getAttribute('data-sb-press') !== '1') {
            el.setAttribute('data-sb-press', '1');
            el.classList.add('sb-pressable');
        }
        if (el.matches(MAGNETIC_SELECTOR)) initMagnetic(el);
    }

    function initPressDelegation() {
        function closestPressable(target) {
            return (target && target.closest) ? target.closest('.sb-pressable') : null;
        }

        function clearAll() {
            each(document.querySelectorAll('.sb-pressable.is-pressing'), function (el) {
                el.classList.remove('is-pressing');
            });
        }

        document.addEventListener('pointerdown', function (e) {
            var el = closestPressable(e.target);
            if (!el || el.disabled) return;
            if (e.pointerType === 'mouse' && e.button !== 0) return;
            el.classList.add('is-pressing');
        }, true);
        document.addEventListener('pointerup', clearAll, true);
        document.addEventListener('pointercancel', clearAll, true);
        window.addEventListener('blur', clearAll);

        document.addEventListener('keydown', function (e) {
            if (e.key !== ' ' && e.key !== 'Enter') return;
            var el = closestPressable(e.target);
            if (!el || el.disabled || el.hasAttribute('data-hold-confirm')) return;
            el.classList.add('is-pressing');
        });
        document.addEventListener('keyup', function (e) {
            if (e.key !== ' ' && e.key !== 'Enter') return;
            var el = closestPressable(e.target);
            if (el) el.classList.remove('is-pressing');
        });
    }

    /* ======================================================================
       5. Origin-Aware Menu
       ====================================================================== */
    function positionOrigin(trigger, menu) {
        var tr = trigger.getBoundingClientRect();
        var mr = menu.getBoundingClientRect();
        if (mr.width < 1 || mr.height < 1) return;
        var ox = clamp(tr.left + (tr.width / 2) - mr.left, 0, mr.width);
        var oy;
        if (mr.top >= tr.bottom - 4) {
            oy = 0;
        } else if (mr.bottom <= tr.top + 4) {
            oy = mr.height;
        } else {
            oy = clamp(tr.top + (tr.height / 2) - mr.top, 0, mr.height);
        }
        menu.style.transformOrigin = ox.toFixed(1) + 'px ' + oy.toFixed(1) + 'px';
    }

    function initOriginMenu(dropdown) {
        if (!isElement(dropdown) || dropdown.getAttribute('data-sb-origin') === '1') return;
        var trigger = dropdown.querySelector('.top-nav-trigger, [data-bs-toggle="dropdown"], .dropdown-toggle');
        var menu = dropdown.querySelector('.top-nav-menu, .dropdown-menu');
        if (!trigger || !menu) return;
        dropdown.setAttribute('data-sb-origin', '1');
        menu.classList.add('sb-origin-menu');

        function isOpen() {
            return dropdown.classList.contains('open') || dropdown.classList.contains('show') || menu.classList.contains('show');
        }

        function refresh() {
            if (isOpen()) positionOrigin(trigger, menu);
        }

        function schedule() {
            requestAnimationFrame(function () {
                refresh();
                requestAnimationFrame(refresh);
            });
        }

        if (window.MutationObserver) {
            new MutationObserver(schedule).observe(dropdown, { attributes: true, attributeFilter: ['class'] });
            new MutationObserver(schedule).observe(menu, { attributes: true, attributeFilter: ['class'] });
        }
        trigger.addEventListener('click', schedule);
        window.addEventListener('resize', refresh);
        refresh();
    }

    /* ======================================================================
       7. Button to Progress
       ====================================================================== */
    function markButtonProgress(form, submitter) {
        var btn = submitter;
        if (!btn || !btn.matches || !btn.matches('button')) {
            btn = form.querySelector('button[type="submit"]:not([disabled]), button:not([type]):not([disabled])');
        }
        if (!btn) return;
        if (!btn.classList.contains('btn') && !btn.hasAttribute('data-btn-progress')) return;
        if (btn.classList.contains('btn-link') || btn.hasAttribute('data-hold-confirm')) return;
        btn.classList.add('sb-btn-progress');
        btn.setAttribute('aria-busy', 'true');
        // If no navigation happens (for example a slow server or a download response),
        // release the button again instead of leaving it stuck in the progress state.
        if (btn.__sbProgressTimer) clearTimeout(btn.__sbProgressTimer);
        btn.__sbProgressTimer = setTimeout(function () {
            btn.__sbProgressTimer = 0;
            if (btn.id === 'aiChatSendButton') return;
            btn.classList.remove('sb-btn-progress');
            btn.removeAttribute('aria-busy');
        }, PROGRESS_RESET_MS);
    }

    function initSendButtonProgress() {
        var sendBtn = document.getElementById('aiChatSendButton');
        if (!sendBtn) return;
        var sync = function () {
            var busy = !!sendBtn.disabled;
            sendBtn.classList.toggle('sb-btn-progress', busy);
            if (busy) sendBtn.setAttribute('aria-busy', 'true');
            else sendBtn.removeAttribute('aria-busy');
        };
        if (window.MutationObserver) {
            new MutationObserver(sync).observe(sendBtn, { attributes: true, attributeFilter: ['disabled'] });
        }
        sync();
    }

    function initNavigationFeedback() {
        // Link clicks: show a skeleton only if the next page takes more than ~140ms.
        document.addEventListener('click', function (e) {
            if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
            var a = (e.target && e.target.closest) ? e.target.closest('a[href]') : null;
            if (!a || isOptedOut(a)) return;
            if (a.target && a.target !== '_self') return;
            if (a.hasAttribute('download')) return;
            var href = a.getAttribute('href') || '';
            if (!href || href.charAt(0) === '#' || /^(javascript|mailto|tel):/i.test(href)) return;
            var url;
            try { url = new URL(a.href, window.location.href); } catch (err) { return; }
            if (url.origin !== window.location.origin) return;
            if (url.pathname === window.location.pathname && url.search === window.location.search && url.hash) return;
            scheduleNavSkeleton();
        });

        // Form submissions (bubble phase, so AJAX handlers that call preventDefault() are skipped).
        document.addEventListener('submit', function (e) {
            if (e.defaultPrevented) return;
            var form = e.target;
            if (!form || form.tagName !== 'FORM') return;
            if (isOptedOut(form)) return;
            if (form.target && form.target !== '_self') return;
            if (form.id !== 'aiChatForm') markButtonProgress(form, e.submitter);
            scheduleNavSkeleton();
        });

        window.addEventListener('pageshow', function () {
            hideNavSkeleton();
            each(document.querySelectorAll('.sb-btn-progress'), function (btn) {
                if (btn.id === 'aiChatSendButton') return;
                if (btn.__sbProgressTimer) { clearTimeout(btn.__sbProgressTimer); btn.__sbProgressTimer = 0; }
                btn.classList.remove('sb-btn-progress');
                btn.removeAttribute('aria-busy');
            });
        });
        window.addEventListener('pagehide', function () {
            // Do not leave a timer alive when the document is being unloaded.
            if (navTimer) { clearTimeout(navTimer); navTimer = 0; }
        });
    }

    /* ======================================================================
       8. Velocity Tilt
       ====================================================================== */
    function initTilt(el) {
        if (!isElement(el) || !el.matches || !el.matches(TILT_SELECTOR)) return;
        if (el.getAttribute('data-sb-tilt')) return;
        // Only content cards tilt: never cards that hold forms, tables or chat/composer
        // controls, because tilting those while typing or scrolling would hurt readability.
        var hasInteractiveContent = el.querySelector('form, table, .table-wrap, input, select, textarea, .ai-chat-log, .ai-chat-composer');
        if (isOptedOut(el) || el.matches('.ai-chat-card, .ai-draft-card, .sb-nav-skeleton') ||
            (el.closest && el.closest('.sb-nav-skeleton')) || hasInteractiveContent) {
            el.setAttribute('data-sb-tilt', 'skip');
            return;
        }
        el.setAttribute('data-sb-tilt', '1');
        el.classList.add('sb-tilt');

        var st = {
            active: false,
            rx: 0,
            ry: 0,
            trx: 0,
            tRy: 0,
            lastX: 0,
            lastY: 0,
            lastT: 0,
            raf: 0,
            scale: 1
        };

        function kick() {
            if (!st.raf) st.raf = requestAnimationFrame(loop);
        }

        function loop() {
            st.raf = 0;
            var t = now();
            var idle = (t - st.lastT) > 90;
            if (!st.active || idle) { st.trx = 0; st.tRy = 0; }
            st.rx += (st.trx - st.rx) * 0.24;
            st.ry += (st.tRy - st.ry) * 0.24;
            if (Math.abs(st.rx) < 0.02) st.rx = 0;
            if (Math.abs(st.ry) < 0.02) st.ry = 0;
            el.style.setProperty('--sb-rx', st.rx.toFixed(3) + 'deg');
            el.style.setProperty('--sb-ry', st.ry.toFixed(3) + 'deg');
            var settled = st.rx === 0 && st.ry === 0;
            if (!settled) {
                el.classList.add('sb-tilting');
                st.raf = requestAnimationFrame(loop);
            } else {
                el.classList.remove('sb-tilting');
            }
        }

        el.addEventListener('pointerenter', function (e) {
            if (!finePointer() || isTextInputPointer(e)) return;
            var r = el.getBoundingClientRect();
            if (r.height > 720) return; // very tall list cards tilt too strongly at the edges
            st.scale = clamp(340 / Math.max(r.height, 120), 0.35, 1);
            st.active = true;
            st.lastX = e.clientX;
            st.lastY = e.clientY;
            st.lastT = now();
        });

        el.addEventListener('pointermove', function (e) {
            if (!st.active || !finePointer() || isTextInputPointer(e)) return;
            var t = now();
            var dx = e.clientX - st.lastX;
            var dy = e.clientY - st.lastY;
            var dt = Math.max(t - st.lastT, 8);
            st.lastX = e.clientX;
            st.lastY = e.clientY;
            st.lastT = t;
            var vx = clamp(dx / dt, -2.5, 2.5);
            var vy = clamp(dy / dt, -2.5, 2.5);
            st.tRy = clamp(vx * 4.6 * st.scale, -3.2 * st.scale, 3.2 * st.scale);
            st.trx = clamp(-vy * 4.6 * st.scale, -3.2 * st.scale, 3.2 * st.scale);
            if (Math.abs(st.trx) > 0.001 || Math.abs(st.tRy) > 0.001) {
                el.classList.add('sb-tilting');
                kick();
            }
        });

        function leave() {
            st.active = false;
            st.trx = 0;
            st.tRy = 0;
            if (st.rx !== 0 || st.ry !== 0) kick();
        }

        el.addEventListener('pointerleave', leave);
        el.addEventListener('pointercancel', leave);
    }

    /* ======================================================================
       9. Hold to Confirm
       ====================================================================== */
    function wireHold(el) {
        if (!isElement(el) || el.getAttribute('data-sb-hold-wired') === '1') return;
        el.setAttribute('data-sb-hold-wired', '1');

        var duration = parseInt(el.getAttribute('data-hold-confirm'), 10);
        if (!duration || duration < 1) duration = 650;
        duration = clamp(duration, 300, 3000);

        var fill = make('span', 'sb-hold-fill');
        fill.setAttribute('aria-hidden', 'true');
        el.insertBefore(fill, el.firstChild);

        var st = {
            holding: false,
            source: '',
            pointerId: null,
            start: 0,
            raf: 0,
            doneAt: 0,
            lastInputAt: 0,
            lastNudgeAt: 0
        };

        function setOk(v) {
            if (v) el.setAttribute('data-sb-hold-ok', '1');
            else el.removeAttribute('data-sb-hold-ok');
        }

        function stopLoop() {
            if (st.raf) { cancelAnimationFrame(st.raf); st.raf = 0; }
        }

        function resetFill(animate) {
            fill.style.transition = animate ? 'width .16s ease' : 'none';
            fill.style.width = '0%';
        }

        function cancelHold(animate) {
            if (!st.holding) return false;
            st.holding = false;
            stopLoop();
            setOk(false);
            el.classList.remove('sb-holding');
            resetFill(animate !== false);
            st.source = '';
            st.pointerId = null;
            return true;
        }

        function tick() {
            if (!st.holding) return;
            var p = clamp((now() - st.start) / duration, 0, 1);
            fill.style.width = (p * 100).toFixed(1) + '%';
            if (p >= 1) {
                completeHold();
                return;
            }
            st.raf = requestAnimationFrame(tick);
        }

        function startHold(source, pointerId) {
            if (el.disabled || st.holding) return;
            if (st.doneAt && (now() - st.doneAt) < 250) return;
            st.holding = true;
            st.source = source;
            st.pointerId = (pointerId == null) ? null : pointerId;
            st.start = now();
            el.classList.remove('sb-hold-done', 'sb-hold-nudge');
            setOk(false);
            resetFill(false);
            el.classList.add('sb-holding');
            if (source === 'pointer' && st.pointerId != null) {
                try { el.setPointerCapture(st.pointerId); } catch (e) { }
            }
            stopLoop();
            st.raf = requestAnimationFrame(tick);
        }

        function completeHold() {
            if (!st.holding) return;
            st.holding = false;
            stopLoop();
            fill.style.width = '100%';
            el.classList.remove('sb-holding');
            el.classList.add('sb-hold-done');
            st.doneAt = now();
            setOk(true);
            // Programmatic activation: the capture listener below allows this one click
            // through, and the original click handler on the button does the real work.
            // The hold itself is the confirmation, so while that handler runs synchronously
            // a single window.confirm() call (used by ai-chat.js for Clear chat) is
            // short-circuited and window.confirm is restored immediately afterwards.
            var realConfirm = window.confirm;
            var bypassed = false;
            try {
                window.confirm = function () { return true; };
                bypassed = true;
            } catch (eAssign) {
                bypassed = false;
            }
            try { el.click(); } catch (e) { }
            if (bypassed) {
                try { window.confirm = realConfirm; } catch (eRestore) { }
            }
            setTimeout(function () { setOk(false); }, 0);
            if (st.pointerId != null) {
                try {
                    if (el.hasPointerCapture && el.hasPointerCapture(st.pointerId)) el.releasePointerCapture(st.pointerId);
                } catch (e2) { }
                st.pointerId = null;
            }
            setTimeout(function () {
                el.classList.remove('sb-hold-done');
                if (!st.holding) {
                    el.classList.remove('sb-holding');
                    resetFill(true);
                }
            }, 520);
        }

        function nudge() {
            var t = now();
            if (t - st.lastNudgeAt < 1400) return;
            st.lastNudgeAt = t;
            el.classList.remove('sb-hold-nudge');
            void el.offsetWidth; // restart the shake animation
            el.classList.add('sb-hold-nudge');
            setTimeout(function () { el.classList.remove('sb-hold-nudge'); }, 460);
            if (typeof window.showToast === 'function') {
                window.showToast('Press and hold to confirm.', 'warning');
            }
        }

        el.addEventListener('pointerdown', function (e) {
            st.lastInputAt = now();
            if (e.pointerType === 'mouse' && e.button !== 0) return;
            if (el.disabled) return;
            startHold('pointer', e.pointerId);
        });

        el.addEventListener('pointermove', function (e) {
            if (!st.holding || st.source !== 'pointer' || e.pointerId !== st.pointerId) return;
            var r = el.getBoundingClientRect();
            if (e.clientX < r.left - 14 || e.clientX > r.right + 14 ||
                e.clientY < r.top - 14 || e.clientY > r.bottom + 14) {
                cancelHold(true);
            }
        });

        el.addEventListener('pointerup', function (e) {
            st.lastInputAt = now();
            if (st.holding && st.source === 'pointer' && e.pointerId === st.pointerId) cancelHold(true);
            if (st.pointerId === e.pointerId) {
                try {
                    if (el.hasPointerCapture && el.hasPointerCapture(e.pointerId)) el.releasePointerCapture(e.pointerId);
                } catch (err) { }
                st.pointerId = null;
            }
        });

        el.addEventListener('pointercancel', function (e) {
            st.lastInputAt = now();
            if (st.holding && st.source === 'pointer') cancelHold(true);
            st.pointerId = null;
        });

        el.addEventListener('keydown', function (e) {
            if (e.key !== ' ' && e.key !== 'Enter' && e.key !== 'Spacebar') return;
            st.lastInputAt = now();
            e.preventDefault();
            if (e.repeat) return;
            startHold('keyboard', null);
        });

        el.addEventListener('keyup', function (e) {
            if (e.key !== ' ' && e.key !== 'Enter' && e.key !== 'Spacebar') return;
            st.lastInputAt = now();
            if (st.holding && st.source === 'keyboard') {
                cancelHold(true);
                nudge();
            }
        });

        el.addEventListener('blur', function () {
            if (st.holding) cancelHold(true);
        });

        // Capture phase: runs before the button's own click handler (e.g. ai-chat.js).
        el.addEventListener('click', function (e) {
            if (el.getAttribute('data-sb-hold-ok') === '1') {
                el.removeAttribute('data-sb-hold-ok');
                return; // hold completed -> let the real handler run
            }
            // Assistive technology may activate the button with a synthetic click (detail 0)
            // without key/pointer events; allow that as a confirmation fallback.
            if (e.detail === 0 && (now() - st.lastInputAt) > 500) return;
            e.preventDefault();
            e.stopImmediatePropagation();
            if (st.doneAt && (now() - st.doneAt) < 800) return; // trailing click after a completed hold
            nudge();
        }, true);

        if (!el.getAttribute('title')) el.setAttribute('title', 'Press and hold to confirm');
    }

    function initHoldToConfirm() {
        var clearBtn = document.getElementById('aiChatClearButton');
        if (clearBtn && !clearBtn.hasAttribute('data-hold-confirm')) {
            clearBtn.setAttribute('data-hold-confirm', '650');
            clearBtn.setAttribute('title', 'Press and hold to clear this chat');
        }
        each(document.querySelectorAll('[data-hold-confirm]'), wireHold);
    }

    /* ======================================================================
       10. Liquid Heart
       ====================================================================== */
    var heartSeq = 0;

    function makeHeart() {
        heartSeq++;
        var gid = 'sb-heart-grad-' + heartSeq;
        var cid = 'sb-heart-clip-' + heartSeq;

        var btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'sb-heart';
        btn.setAttribute('aria-pressed', 'false');
        btn.setAttribute('aria-label', 'Mark this answer as helpful (this browser only)');
        btn.title = 'Helpful? (this browser only)';
        // Static markup only (no user or server text): outline heart + clipped liquid layer.
        btn.innerHTML =
            '<svg class="sb-heart-svg" viewBox="0 0 32 30" aria-hidden="true" focusable="false">' +
                '<defs>' +
                    '<clipPath id="' + cid + '"><path d="' + HEART_PATH + '"/></clipPath>' +
                    '<linearGradient id="' + gid + '" x1="0" y1="0" x2="0" y2="1">' +
                        '<stop offset="0" stop-color="#fb7185"></stop>' +
                        '<stop offset="1" stop-color="#e11d48"></stop>' +
                    '</linearGradient>' +
                '</defs>' +
                '<path class="sb-heart-outline" d="' + HEART_PATH + '"></path>' +
                '<g clip-path="url(#' + cid + ')">' +
                    '<g class="sb-heart-liquid">' +
                        '<rect x="0" y="8" width="32" height="26" fill="url(#' + gid + ')"></rect>' +
                        '<path class="sb-heart-wave" d="M-16 10 Q-12 6 -8 10 T0 10 T8 10 T16 10 T24 10 T32 10 T40 10 T48 10 V36 H-16 Z" fill="url(#' + gid + ')"></path>' +
                    '</g>' +
                '</g>' +
            '</svg>';

        btn.addEventListener('click', function () {
            var liked = btn.classList.toggle('is-liked');
            btn.setAttribute('aria-pressed', liked ? 'true' : 'false');
            btn.classList.remove('sb-heart-burst');
            if (liked) {
                void btn.offsetWidth; // restart the pop + droplet animations
                btn.classList.add('sb-heart-burst');
                setTimeout(function () { btn.classList.remove('sb-heart-burst'); }, 720);
            }
        });
        return btn;
    }

    function processChatRow(row, allowHandoff) {
        if (!isElement(row) || !row.classList || !row.classList.contains('ai-chat-row')) return;
        if (!row.classList.contains('ai-chat-row-assistant')) return;
        if (row.hasAttribute('data-typing') || row.querySelector('[data-typing]')) {
            processTypingRow(row);
            return;
        }
        var bubble = row.querySelector('.ai-chat-bubble');
        if (!bubble || bubble.classList.contains('ai-chat-bubble-typing')) return;

        if (allowHandoff && motionAllowed()) {
            row.classList.add('sb-handoff');
            setTimeout(function () { row.classList.remove('sb-handoff'); }, 720);
        }
        if (bubble.classList.contains('ai-chat-bubble-error') || bubble.classList.contains('ai-chat-bubble-warning')) return;
        if (row.querySelector('.sb-heart-row')) return;

        var wrap = make('div', 'sb-heart-row');
        wrap.appendChild(makeHeart());
        bubble.appendChild(wrap);
    }

    /* ======================================================================
       Scan / observer
       ====================================================================== */
    function scanAll(root) {
        root = root || document;
        if (!root.querySelectorAll) return;
        each(root.querySelectorAll('input'), enhanceSearchField);
        each(root.querySelectorAll(PILL_SELECTOR), initPillGroup);
        each(root.querySelectorAll(PRESSABLE_SELECTOR), enhancePressable);
        each(root.querySelectorAll(ORIGIN_SELECTOR), initOriginMenu);
        each(root.querySelectorAll(TILT_SELECTOR), initTilt);
        each(root.querySelectorAll('[data-hold-confirm]'), wireHold);
    }

    function isInjected(node) {
        return !!(node && node.closest && node.closest('.sb-heart-row, .sb-skeleton-lines, .sb-pill-glide, .sb-hold-fill, .sb-nav-skeleton'));
    }

    function initObserver() {
        if (!window.MutationObserver || !document.body) return;
        var scanTimer = 0;
        var pendingScan = false;

        var observer = new MutationObserver(function (mutations) {
            var addedRows = [];
            var needScan = false;
            each(mutations, function (m) {
                each(m.addedNodes, function (n) {
                    if (!isElement(n) || isInjected(n)) return;
                    needScan = true;
                    if (n.matches && n.matches('.ai-chat-row')) {
                        addedRows.push(n);
                        return;
                    }
                    if (n.querySelectorAll) {
                        each(n.querySelectorAll('.ai-chat-row'), function (r) { addedRows.push(r); });
                    }
                });
            });

            if (addedRows.length) {
                each(addedRows, function (row) { processChatRow(row, true); });
            }
            if (needScan && !pendingScan) {
                pendingScan = true;
                scanTimer = setTimeout(function () {
                    scanTimer = 0;
                    pendingScan = false;
                    scanAll(document);
                    // Newly added assistant rows that were not direct .ai-chat-row children.
                    each(document.querySelectorAll('.ai-chat-row-assistant'), function (row) {
                        processChatRow(row, false);
                    });
                }, 40);
            }
        });
        observer.observe(document.body, { childList: true, subtree: true });
    }

    /* ======================================================================
       Init
       ====================================================================== */
    onReady(function () {
        initHoldToConfirm();
        scanAll(document);
        each(document.querySelectorAll('.ai-chat-row'), function (row) {
            processChatRow(row, false);
        });
        initSendButtonProgress();
        initPressDelegation();
        initNavigationFeedback();
        initObserver();

        window.SupplyMotion = {
            version: '1.0',
            effects: [
                'search-expand', 'skeleton-handoff', 'tab-pill-glide', 'toggle-squash',
                'origin-aware-menu', 'magnetic-button', 'button-to-progress',
                'velocity-tilt', 'hold-to-confirm', 'liquid-heart'
            ],
            reducedMotion: function () { return !motionAllowed(); },
            refresh: function () { scanAll(document); }
        };
    });
})();
