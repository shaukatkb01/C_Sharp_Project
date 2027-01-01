(function () {
    'use strict';

    // AI provider settings: per-provider connection test (AJAX, anti-forgery protected).
    // All server messages are inserted with textContent so provider-supplied text is never parsed as HTML.
    function showResult(resultBox, data, httpStatus, networkOk) {
        var success = !!(networkOk && data && data.success);
        var category = (data && data.category) || (httpStatus === 403 ? 'forbidden' : 'request_failed');
        var warning = category === 'rate_limited' || category === 'not_configured' || category === 'forbidden' || category === 'invalid_provider';

        resultBox.hidden = false;
        resultBox.className = 'ai-test-result alert ' + (success ? 'alert-success' : (warning ? 'alert-warning' : 'alert-danger'));
        resultBox.textContent = '';

        var main = document.createElement('div');
        main.textContent = (data && data.message)
            ? data.message
            : (success ? 'Connection successful.' : 'Connection test failed (HTTP ' + httpStatus + ').');
        resultBox.appendChild(main);

        var metaParts = [];
        if (data && data.displayName) metaParts.push('Provider: ' + data.displayName);
        if (data && data.model) metaParts.push('Model: ' + data.model);
        if (data && typeof data.latencyMs === 'number') metaParts.push('Latency: ' + data.latencyMs + ' ms');
        if (data && data.statusCode) metaParts.push('HTTP: ' + data.statusCode);
        if (data && typeof data.retryAfterSeconds === 'number' && data.retryAfterSeconds > 0) {
            metaParts.push('Retry after about ' + data.retryAfterSeconds + ' s');
        }

        if (metaParts.length) {
            var meta = document.createElement('div');
            meta.className = 'ai-test-meta';
            meta.textContent = metaParts.join(' · ');
            resultBox.appendChild(meta);
        }

        if (data && data.replyPreview) {
            var reply = document.createElement('div');
            reply.className = 'ai-test-meta';
            reply.textContent = 'Reply preview: ' + data.replyPreview;
            resultBox.appendChild(reply);
        }
    }

    document.querySelectorAll('[data-ai-test-form]').forEach(function (form) {
        var button = form.querySelector('[data-ai-test-button]');
        var providerName = form.getAttribute('data-provider') || '';
        var resultBox = document.querySelector('[data-ai-result="' + providerName + '"]');
        if (!button || !resultBox) return;

        form.addEventListener('submit', function (event) {
            event.preventDefault();
            if (button.disabled) return;

            var originalLabel = button.textContent;
            button.disabled = true;
            button.textContent = 'Testing ' + providerName + '…';
            resultBox.hidden = true;
            resultBox.className = 'ai-test-result';
            resultBox.textContent = '';

            fetch(form.action, {
                method: 'POST',
                body: new FormData(form),
                credentials: 'same-origin',
                headers: { 'Accept': 'application/json' }
            })
                .then(function (response) {
                    return response.text().then(function (text) {
                        var data = null;
                        try { data = JSON.parse(text); } catch (e) { data = null; }
                        showResult(resultBox, data, response.status, response.ok);
                        if (window.showToast) {
                            var ok = !!(data && data.success && response.ok);
                            window.showToast(ok ? 'Connection successful.' : 'Connection test did not succeed.', ok ? 'success' : 'warning');
                        }
                    });
                })
                .catch(function () {
                    showResult(resultBox, {
                        success: false,
                        category: 'request_failed',
                        message: 'Could not run the connection test. Check the app/network connection and try again.'
                    }, 0, true);
                    if (window.showToast) window.showToast('Connection test did not run.', 'danger');
                })
                .then(function () {
                    button.disabled = false;
                    button.textContent = originalLabel;
                });
        });
    });
})();
