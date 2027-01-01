/* ==========================================================================
   Supply Branch - Admin UI behaviour
   - DataTables 2 for tables marked with data-datatable (jQuery + local vendor)
   - HTMX glue: swap lifecycle, error toasts, report/task busy states
   - Image lightbox trigger (Alpine.js modal lives in _Layout.cshtml)
   - Toast bridge for HX-Trigger responses: {"ui-toast":{"message":"...","type":"success"}}
   No page-specific logic lives here; existing site.js / motion.js / ai-chat.js
   behaviour is left untouched.
   ========================================================================== */
(function () {
    'use strict';

    function hasJQuery() {
        return typeof window.jQuery === 'function';
    }

    // ---------- DataTables ----------
    function initDataTables(root) {
        if (!hasJQuery() || !window.jQuery.fn || !window.jQuery.fn.DataTable) return;

        var $ = window.jQuery;
        var scope = root && root.querySelectorAll ? root : document;

        scope.querySelectorAll('table[data-datatable]').forEach(function (table) {
            if ($.fn.DataTable.isDataTable(table)) return;

            var length = parseInt(table.getAttribute('data-page-length') || '10', 10);
            if (isNaN(length) || length < 1) length = 10;

            try {
                $(table).DataTable({
                    pageLength: length,
                    lengthMenu: [[10, 25, 50, 100, -1], [10, 25, 50, 100, 'All']],
                    order: [],
                    autoWidth: false,
                    layout: {
                        topStart: 'pageLength',
                        topEnd: 'search',
                        bottomStart: 'info',
                        bottomEnd: 'paging'
                    },
                    language: {
                        search: '',
                        searchPlaceholder: 'Filter records...',
                        lengthMenu: '_MENU_ per page',
                        info: 'Showing _START_ to _END_ of _TOTAL_ records',
                        infoEmpty: 'Showing 0 records',
                        infoFiltered: '(filtered from _MAX_ total records)',
                        zeroRecords: 'No matching records found',
                        emptyTable: 'No records available',
                        paginate: { previous: 'Prev', next: 'Next' }
                    }
                });
            } catch (e) {
                // Never break the page if DataTables cannot initialise a table.
                if (window.console && console.warn) console.warn('DataTables init failed', e);
            }
        });
    }

    // ---------- HTMX lifecycle ----------
    function wireHtmx() {
        if (!window.htmx || typeof document.body === 'undefined') return;

        document.body.addEventListener('htmx:beforeRequest', function (event) {
            var target = event.detail && event.detail.target;
            if (target && target.id === 'reportPage') target.classList.add('is-swapping');
        });

        document.body.addEventListener('htmx:afterSwap', function (event) {
            var target = event.detail && event.detail.target;
            if (target && target.id === 'reportPage') target.classList.remove('is-swapping');
            initDataTables(document);
            window.dispatchEvent(new Event('resize'));
        });

        document.body.addEventListener('htmx:afterRequest', function (event) {
            var target = event.detail && event.detail.target;
            if (target && target.id === 'reportPage') target.classList.remove('is-swapping');
        });

        function showHtmxError() {
            if (typeof window.showToast === 'function') {
                window.showToast('The request could not be completed. Please try again.', 'danger');
            }
        }
        document.body.addEventListener('htmx:responseError', showHtmxError);
        document.body.addEventListener('htmx:sendError', showHtmxError);
    }

    // ---------- Server-sent toasts (HX-Trigger: ui-toast) ----------
    function wireToasts() {
        document.body.addEventListener('ui-toast', function (event) {
            var detail = event.detail || {};
            if (detail.message && typeof window.showToast === 'function') {
                window.showToast(detail.message, detail.type || 'success');
            }
        });
    }

    // ---------- Lightbox (Bootstrap-Icons + Alpine modal) ----------
    function wireLightbox() {
        document.addEventListener('click', function (event) {
            var trigger = event.target && event.target.closest ? event.target.closest('[data-preview], [data-lightbox]') : null;
            if (!trigger) return;
            // Hover preview on PS Comm search: keep anchor/button defaults untouched.
            if (trigger.tagName === 'A' && trigger.getAttribute('href') && trigger.getAttribute('href') !== '#') {
                return;
            }
            event.preventDefault();
            var img = trigger.tagName === 'IMG' ? trigger : trigger.querySelector('img');
            var src = trigger.getAttribute('data-lightbox') || trigger.getAttribute('data-preview') || (img && img.src) || '';
            if (!src) return;
            var alt = (img && img.alt) || trigger.getAttribute('title') || 'Preview';
            if (window.Alpine) {
                window.dispatchEvent(new CustomEvent('ui-lightbox', { detail: { src: src, alt: alt } }));
            } else {
                window.open(src, '_blank', 'noopener');
            }
        });
    }

    function init() {
        initDataTables(document);
        wireLightbox();
        // Let the mirrored table scrollbars (site.js) recalculate widths after DataTables wraps tables.
        if (window.jQuery && window.jQuery.fn && window.jQuery.fn.DataTable && document.querySelector('table.dataTable')) {
            window.dispatchEvent(new Event('resize'));
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', function () {
            wireHtmx();
            wireToasts();
            init();
        });
    } else {
        wireHtmx();
        wireToasts();
        init();
    }

    // exposed for debugging / future pages
    window.SupplyUi = {
        initDataTables: initDataTables
    };
})();
