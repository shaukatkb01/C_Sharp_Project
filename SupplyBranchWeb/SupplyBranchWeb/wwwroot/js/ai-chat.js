(function () {
    'use strict';

    // AI Assistant chat (AJAX, anti-forgery protected). Phase 4 adds an optional read-only tool
    // "source" line under assistant replies. Phase 5: when a reply prepares a pending indent draft
    // (data.pendingDraft), the page reloads so the server-rendered draft card (Confirm / Cancel
    // forms) is shown; nothing is saved from this script. Phase 6: the same reload happens for a
    // pending supply draft (data.pendingSupplyDraft) shown on the supply draft card. Phase 8: the same
    // reload happens for a pending action draft (data.pendingActionDraft) shown on the action draft
    // card. Phase 11: the same reload happens for a pending agent draft (data.pendingAgentDraft) shown
    // on the agent draft card. This script never submits or confirms any card - only the user's button
    // click does that.
    // Phase 12: image / audio / PDF attachment picker (paperclip or drag & drop). Files stay in the browser
    // as pending selections until Send; they are validated here (type, count, size) and posted as
    // multipart form data with the message. Previews use local object URLs only; the server keeps just
    // the file name / type / size in the chat history, never the bytes.
    // All user-, provider- and server-supplied text is inserted with textContent only, never as HTML.
    var root = document.getElementById('aiChat');
    if (!root) return;

    var form = document.getElementById('aiChatForm');
    var input = document.getElementById('aiChatInput');
    var sendButton = document.getElementById('aiChatSendButton');
    var counter = document.getElementById('aiChatCounter');
    var log = document.getElementById('aiChatLog');
    var empty = document.getElementById('aiChatEmpty');
    var suggestions = document.getElementById('aiChatSuggestions');
    var clearButton = document.getElementById('aiChatClearButton');
    var attachButton = document.getElementById('aiChatAttachButton');
    var attachInput = document.getElementById('aiChatAttachmentInput');
    var attachStrip = document.getElementById('aiChatAttachments');

    if (!form || !input || !sendButton || !log) return;

    var sendUrl = root.getAttribute('data-send-url') || '';
    var clearUrl = root.getAttribute('data-clear-url') || '';
    var maxLength = parseInt(root.getAttribute('data-max-length'), 10) || 4000;
    var attachmentsSupported = root.getAttribute('data-attachments-supported') === '1';
    var maxFiles = parseInt(root.getAttribute('data-max-files'), 10) || 3;
    var maxImageBytes = parseInt(root.getAttribute('data-max-image-bytes'), 10) || (4 * 1024 * 1024);
    var maxAudioBytes = parseInt(root.getAttribute('data-max-audio-bytes'), 10) || (8 * 1024 * 1024);
    var maxPdfBytes = parseInt(root.getAttribute('data-max-pdf-bytes'), 10) || (8 * 1024 * 1024);
    var maxTotalBytes = parseInt(root.getAttribute('data-max-total-bytes'), 10) || (12 * 1024 * 1024);
    var tokenInput = form.querySelector('input[name="__RequestVerificationToken"]');
    var busy = false;

    // Must match AiChatService.AttachmentOnlyPrompt on the server.
    var defaultAttachPrompt = 'Please look at the attached file and tell me what it contains.';

    var IMAGE_MIME = { 'image/png': 1, 'image/jpeg': 1, 'image/webp': 1, 'image/gif': 1 };
    var AUDIO_MIME = {
        'audio/mpeg': 1, 'audio/mp3': 1, 'audio/wav': 1, 'audio/x-wav': 1, 'audio/wave': 1,
        'audio/ogg': 1, 'audio/flac': 1, 'audio/x-flac': 1, 'audio/mp4': 1, 'audio/m4a': 1,
        'audio/x-m4a': 1, 'audio/aac': 1, 'audio/aiff': 1, 'audio/x-aiff': 1
    };
    var PDF_MIME = { 'application/pdf': 1, 'application/x-pdf': 1 };
    var IMAGE_EXT = /\.(png|jpe?g|webp|gif)$/i;
    var AUDIO_EXT = /\.(mp3|wav|ogg|oga|flac|m4a|aac|aif|aiff)$/i;
    var PDF_EXT = /\.pdf$/i;

    var pendingFiles = [];   // { file, kind, name, size, url } waiting to be sent
    var objectUrls = [];     // every blob URL created on this page (pending + already sent bubbles)

    function tell(message, tone) {
        if (window.showToast) window.showToast(message, tone || 'warning');
    }

    function bytesLabel(bytes) {
        if (bytes < 1024) return bytes + ' B';
        if (bytes < 1048576) return Math.max(1, Math.round(bytes / 1024)) + ' KB';
        return (bytes / 1048576).toFixed(1).replace(/\.0$/, '') + ' MB';
    }

    // Client-side hint only; the server re-validates the real file signature and size.
    function classifyFile(file) {
        var type = (file.type || '').toLowerCase();
        var name = file.name || '';
        if (IMAGE_MIME[type]) return 'image';
        if (AUDIO_MIME[type]) return 'audio';
        if (PDF_MIME[type]) return 'pdf';
        if (IMAGE_EXT.test(name) && (!type || type.indexOf('image/') === 0)) return 'image';
        if (AUDIO_EXT.test(name) && (!type || type.indexOf('audio/') === 0 || type === 'application/octet-stream')) return 'audio';
        // Some browsers report an empty type or application/octet-stream for local PDFs; the server sniffs the real bytes.
        if (PDF_EXT.test(name) && (!type || type === 'application/pdf' || type === 'application/x-pdf' || type === 'application/octet-stream')) return 'pdf';
        return null;
    }

    function kindLabel(kind, plural) {
        if (kind === 'image') return plural ? 'Images' : 'Image';
        if (kind === 'pdf') return plural ? 'PDF files' : 'PDF';
        return plural ? 'Audio files' : 'Audio file';
    }

    function kindLimit(kind) {
        if (kind === 'image') return maxImageBytes;
        if (kind === 'pdf') return maxPdfBytes;
        return maxAudioBytes;
    }

    function pendingTotalBytes() {
        return pendingFiles.reduce(function (sum, item) { return sum + item.size; }, 0);
    }

    function removePending(item) {
        var index = pendingFiles.indexOf(item);
        if (index < 0) return;
        pendingFiles.splice(index, 1);
        var urlIndex = objectUrls.indexOf(item.url);
        if (urlIndex >= 0) objectUrls.splice(urlIndex, 1);
        try { URL.revokeObjectURL(item.url); } catch (e) { }
        renderPending();
    }

    function clearPending() {
        // Blob URLs of already-sent bubbles stay alive so their previews keep working until reload.
        pendingFiles = [];
        renderPending();
    }

    function revokeObjectUrls() {
        objectUrls.forEach(function (url) { try { URL.revokeObjectURL(url); } catch (e) { } });
        objectUrls = [];
        pendingFiles = [];
        renderPending();
    }

    function addFiles(fileList) {
        if (!attachmentsSupported || busy || !fileList || fileList.length === 0) return;

        for (var i = 0; i < fileList.length; i++) {
            var file = fileList[i];
            var name = file.name || 'attachment';
            var kind = classifyFile(file);

            if (!kind) {
                tell('"' + name + '" is not a supported image, audio or PDF file. Images: PNG, JPEG, WEBP, GIF. Audio: MP3, WAV, OGG, FLAC, M4A, AAC, AIFF. Documents: PDF.', 'warning');
                continue;
            }
            if (file.size <= 0) {
                tell('"' + name + '" is empty.', 'warning');
                continue;
            }
            var duplicate = pendingFiles.some(function (item) {
                return item.file.name === file.name && item.file.size === file.size && item.file.lastModified === file.lastModified;
            });
            if (duplicate) continue;
            if (pendingFiles.length >= maxFiles) {
                tell('You can attach at most ' + maxFiles + ' files per message.', 'warning');
                break;
            }
            var perFileLimit = kindLimit(kind);
            if (file.size > perFileLimit) {
                tell(kindLabel(kind, false) + ' "' + name + '" is too large (' + bytesLabel(file.size) + '). ' +
                    kindLabel(kind, true) + ' can be at most ' + bytesLabel(perFileLimit) + ' each.', 'warning');
                continue;
            }
            if (pendingTotalBytes() + file.size > maxTotalBytes) {
                tell('The attachments are too large together. The total limit is ' + bytesLabel(maxTotalBytes) + ' per message.', 'warning');
                continue;
            }

            var url = URL.createObjectURL(file);
            objectUrls.push(url);
            pendingFiles.push({ file: file, kind: kind, name: name, size: file.size, url: url });
        }

        renderPending();
    }

    function renderPending() {
        if (!attachStrip) return;
        while (attachStrip.firstChild) attachStrip.removeChild(attachStrip.firstChild);

        if (pendingFiles.length === 0) {
            attachStrip.hidden = true;
            return;
        }

        attachStrip.hidden = false;
        pendingFiles.forEach(function (item) {
            var chip = document.createElement('div');
            chip.className = 'ai-attachment-chip';
            chip.setAttribute('data-kind', item.kind);

            if (item.kind === 'image') {
                var thumb = document.createElement('img');
                thumb.className = 'ai-attachment-thumb';
                thumb.src = item.url;
                thumb.alt = '';
                chip.appendChild(thumb);
            } else {
                var iconWrap = document.createElement('span');
                iconWrap.className = 'ai-attachment-icon';
                var icon = document.createElement('i');
                icon.className = item.kind === 'pdf' ? 'bi bi-file-earmark-pdf' : 'bi bi-music-note-beamed';
                icon.setAttribute('aria-hidden', 'true');
                iconWrap.appendChild(icon);
                chip.appendChild(iconWrap);
            }

            var meta = document.createElement('span');
            meta.className = 'ai-attachment-meta';
            var nameEl = document.createElement('span');
            nameEl.className = 'ai-attachment-name';
            nameEl.textContent = item.name;
            nameEl.title = item.name;
            var sizeEl = document.createElement('span');
            sizeEl.className = 'ai-attachment-size';
            sizeEl.textContent = item.kind + ' · ' + bytesLabel(item.size);
            meta.appendChild(nameEl);
            meta.appendChild(sizeEl);
            chip.appendChild(meta);

            var remove = document.createElement('button');
            remove.type = 'button';
            remove.className = 'ai-attachment-remove';
            remove.title = 'Remove attachment';
            remove.setAttribute('aria-label', 'Remove attachment ' + item.name);
            var x = document.createElement('i');
            x.className = 'bi bi-x-lg';
            x.setAttribute('aria-hidden', 'true');
            remove.appendChild(x);
            remove.addEventListener('click', function () {
                if (busy) return;
                removePending(item);
            });
            chip.appendChild(remove);

            attachStrip.appendChild(chip);
        });
    }

    function fillAttachmentPreviews(container, files) {
        files.forEach(function (item) {
            if (item.kind === 'image') {
                var imageWrap = document.createElement('div');
                imageWrap.className = 'ai-chat-bubble-image-wrap';
                var img = document.createElement('img');
                img.className = 'ai-chat-bubble-image';
                img.src = item.url;
                img.alt = item.name || 'Attached image';
                imageWrap.appendChild(img);
                container.appendChild(imageWrap);
            } else if (item.kind === 'pdf') {
                var pdfWrap = document.createElement('div');
                pdfWrap.className = 'ai-chat-bubble-file';
                var pdfIcon = document.createElement('i');
                pdfIcon.className = 'bi bi-file-earmark-pdf';
                pdfIcon.setAttribute('aria-hidden', 'true');
                pdfWrap.appendChild(pdfIcon);
                var pdfLink = document.createElement('a');
                pdfLink.className = 'ai-chat-bubble-pdf-link';
                pdfLink.href = item.url;
                pdfLink.target = '_blank';
                pdfLink.rel = 'noopener';
                pdfLink.textContent = (item.name || 'document.pdf') + ' · ' + bytesLabel(item.size);
                pdfWrap.appendChild(pdfLink);
                container.appendChild(pdfWrap);
            } else {
                var audioWrap = document.createElement('div');
                audioWrap.className = 'ai-chat-bubble-file';
                var audio = document.createElement('audio');
                audio.className = 'ai-chat-bubble-audio';
                audio.controls = true;
                audio.preload = 'metadata';
                audio.src = item.url;
                audioWrap.appendChild(audio);
                var label = document.createElement('span');
                label.textContent = (item.name || 'audio') + ' · ' + bytesLabel(item.size);
                audioWrap.appendChild(label);
                container.appendChild(audioWrap);
            }
        });
    }

    function rowCount() {
        return log.querySelectorAll('.ai-chat-row').length;
    }

    function scrollToBottom() {
        log.scrollTop = log.scrollHeight;
    }

    function setEmptyVisible(visible) {
        if (empty) empty.hidden = !visible;
        if (suggestions) suggestions.hidden = !visible;
    }

    function updateCounter() {
        if (!counter) return;
        var length = input.value.length;
        counter.textContent = length + ' / ' + maxLength;
        counter.classList.toggle('ai-chat-counter-near', length >= Math.floor(maxLength * 0.9));
    }

    function autoGrow() {
        input.style.height = 'auto';
        input.style.height = Math.min(input.scrollHeight, 180) + 'px';
    }

    function setBusy(state) {
        busy = state;
        input.disabled = state;
        sendButton.disabled = state;
        sendButton.textContent = state ? 'Sending…' : 'Send';
        if (attachButton) attachButton.disabled = state || !attachmentsSupported;
        if (attachInput) attachInput.disabled = state || !attachmentsSupported;
        if (attachStrip) attachStrip.classList.toggle('ai-chat-attachments-busy', state);
        if (clearButton) clearButton.disabled = state || rowCount() === 0;
        if (!state) input.focus();
    }

    function removeRow(row) {
        if (row && row.parentNode) row.parentNode.removeChild(row);
    }

    function createBubble(role, text, metaText, extraClass, source, files) {
        var row = document.createElement('div');
        row.className = 'ai-chat-row ' + (role === 'user' ? 'ai-chat-row-user' : 'ai-chat-row-assistant');

        var bubble = document.createElement('div');
        bubble.className = 'ai-chat-bubble' + (extraClass ? ' ' + extraClass : '');

        var roleEl = document.createElement('div');
        roleEl.className = 'ai-chat-role';
        roleEl.textContent = role === 'user' ? 'You' : 'Assistant';
        bubble.appendChild(roleEl);

        if (files && files.length > 0) {
            var attachmentsEl = document.createElement('div');
            attachmentsEl.className = 'ai-chat-bubble-attachments';
            fillAttachmentPreviews(attachmentsEl, files);
            bubble.appendChild(attachmentsEl);
        }

        var textEl = document.createElement('div');
        textEl.className = 'ai-chat-text';
        textEl.textContent = text || '';
        bubble.appendChild(textEl);

        if (source && (source.label || source.detail)) {
            var sourceParts = [];
            if (source.label) sourceParts.push(source.label);
            if (source.detail) sourceParts.push(source.detail);
            var sourceText = 'Source: ' + sourceParts.join(' — ');
            if (source.verifiedSummary) sourceText += ' (verified summary)';
            var sourceEl = document.createElement('div');
            sourceEl.className = 'ai-chat-source';
            sourceEl.textContent = sourceText;
            bubble.appendChild(sourceEl);
        }

        if (metaText) {
            var metaEl = document.createElement('div');
            metaEl.className = 'ai-chat-meta-line';
            metaEl.textContent = metaText;
            bubble.appendChild(metaEl);
        }

        row.appendChild(bubble);
        return row;
    }

    function appendBubble(role, text, metaText, extraClass, source, files) {
        var row = createBubble(role, text, metaText, extraClass, source, files);
        log.appendChild(row);
        return row;
    }

    function appendTyping() {
        var row = document.createElement('div');
        row.className = 'ai-chat-row ai-chat-row-assistant';
        row.setAttribute('data-typing', '1');

        var bubble = document.createElement('div');
        bubble.className = 'ai-chat-bubble ai-chat-bubble-typing';

        var roleEl = document.createElement('div');
        roleEl.className = 'ai-chat-role';
        roleEl.textContent = 'Assistant';
        bubble.appendChild(roleEl);

        var textEl = document.createElement('div');
        textEl.className = 'ai-chat-text ai-chat-typing';
        textEl.textContent = 'Thinking…';
        bubble.appendChild(textEl);

        row.appendChild(bubble);
        log.appendChild(row);
        return row;
    }

    function buildMeta(data) {
        if (!data) return '';
        var parts = [];
        if (data.displayName) parts.push(data.displayName);
        if (data.model) parts.push(data.model);
        if (typeof data.latencyMs === 'number' && data.latencyMs > 0) parts.push((data.latencyMs / 1000).toFixed(1) + ' s');
        if (typeof data.remainingToday === 'number' && data.remainingToday >= 0) parts.push('Today remaining: ' + data.remainingToday);
        if (typeof data.retryAfterSeconds === 'number' && data.retryAfterSeconds > 0) parts.push('Retry after about ' + data.retryAfterSeconds + ' s');
        return parts.join(' · ');
    }

    function errorTone(category) {
        return (category === 'rate_limited' || category === 'local_limit' || category === 'not_configured' ||
            category === 'attachments_unsupported' || category === 'attachment_type_not_allowed' ||
            category === 'attachment_too_large' || category === 'attachments_too_large' ||
            category === 'too_many_attachments' || category === 'empty_attachment')
            ? 'ai-chat-bubble-warning'
            : 'ai-chat-bubble-error';
    }

    function readJson(response) {
        var contentType = response.headers.get('content-type') || '';
        if (response.redirected || contentType.indexOf('application/json') === -1) {
            return Promise.resolve({ ok: false, status: response.status, nonJson: true, data: null });
        }
        return response.text().then(function (text) {
            var data = null;
            try { data = JSON.parse(text); } catch (e) { data = null; }
            return { ok: response.ok, status: response.status, nonJson: false, data: data };
        });
    }

    function restoreFailedSend(userRow, text) {
        removeRow(userRow);
        if (!input.value && text) {
            input.value = text;
            updateCounter();
            autoGrow();
        }
    }

    function sendMessage() {
        if (busy) return;

        var text = input.value.trim();
        if (!text && pendingFiles.length === 0) {
            input.focus();
            return;
        }
        if (text.length > maxLength) {
            tell('Message is too long (max ' + maxLength + ' characters).', 'warning');
            return;
        }
        if (pendingFiles.length > 0 && !attachmentsSupported) {
            tell('Attachments are not available with the selected provider.', 'warning');
            return;
        }

        var sendingFiles = pendingFiles.slice();
        var displayText = text || (sendingFiles.length > 0 ? defaultAttachPrompt : '');

        setBusy(true);
        setEmptyVisible(false);

        var userRow = appendBubble('user', displayText, '', '', null, sendingFiles);
        var typingRow = appendTyping();
        scrollToBottom();

        var body = new FormData();
        if (tokenInput) body.append('__RequestVerificationToken', tokenInput.value);
        body.append('message', text);
        for (var i = 0; i < sendingFiles.length; i++) {
            body.append('attachments', sendingFiles[i].file, sendingFiles[i].file.name || 'attachment');
        }

        fetch(sendUrl, {
            method: 'POST',
            body: body,
            credentials: 'same-origin',
            headers: { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' }
        })
            .then(readJson)
            .then(function (result) {
                removeRow(typingRow);

                if (result.nonJson || !result.data) {
                    restoreFailedSend(userRow, text);
                    var failureText;
                    if (result.status === 413) {
                        failureText = 'The attachments are too large for the server. Please use smaller files and try again.';
                    } else if (result.status === 400) {
                        // The server stopped the request before the action ran (for example a request over
                        // the size cap or an expired page token); pending files and text are kept below.
                        failureText = 'The server rejected the request before it was processed. The page may have been open for too long, or the attachments may be too large for one request. Your text and selected files are kept below - reload the page and sign in again if this keeps happening.';
                    } else {
                        failureText = 'Your session may have expired or the server returned an unexpected response. Refresh the page and sign in again.';
                    }
                    appendBubble('assistant', failureText, '', 'ai-chat-bubble-error');
                    setBusy(false);
                    scrollToBottom();
                    return;
                }

                var data = result.data;
                if (result.ok && data.success === true) {
                    input.value = '';
                    updateCounter();
                    autoGrow();
                    if (sendingFiles.length > 0) clearPending();
                    if (data.pendingDraft === true || data.pendingSupplyDraft === true || data.pendingActionDraft === true || data.pendingAgentDraft === true) {
                        // Phase 5/6/8/11: the server renders the saved reply and the draft card with real
                        // Confirm / Cancel forms; reload so the user reviews the draft before saving.
                        window.location.reload();
                        return;
                    }
                    appendBubble('assistant', data.reply || '', buildMeta(data), '', data.source || null);
                    setBusy(false);
                    scrollToBottom();
                    return;
                }

                // Failed send: keep the pending attachments (and the text) so the user can retry.
                restoreFailedSend(userRow, text);
                var category = data.category || 'request_failed';
                var message = data.message || ('The AI request failed (HTTP ' + result.status + '). Please try again.');
                appendBubble('assistant', message, buildMeta(data), errorTone(category));
                setBusy(false);
                scrollToBottom();
            })
            .catch(function () {
                removeRow(typingRow);
                restoreFailedSend(userRow, text);
                appendBubble(
                    'assistant',
                    'Could not reach the server. Check your connection and try again.',
                    '',
                    'ai-chat-bubble-error');
                setBusy(false);
                scrollToBottom();
            });
    }

    form.addEventListener('submit', function (event) {
        event.preventDefault();
        sendMessage();
    });

    input.addEventListener('keydown', function (event) {
        if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
            event.preventDefault();
            sendMessage();
        }
    });

    input.addEventListener('input', function () {
        updateCounter();
        autoGrow();
    });

    // ---------- Phase 12: attachment picker, drag & drop, pending chips ----------
    if (attachButton && attachInput) {
        if (!attachmentsSupported) {
            attachButton.disabled = true;
            attachInput.disabled = true;
        }

        attachButton.addEventListener('click', function () {
            if (busy || !attachmentsSupported) return;
            attachInput.click();
        });

        attachInput.addEventListener('change', function () {
            if (attachInput.files && attachInput.files.length > 0) addFiles(attachInput.files);
            attachInput.value = '';
        });
    }

    function draggingFiles(event) {
        var dt = event.dataTransfer;
        if (!dt) return false;
        if (dt.files && dt.files.length > 0) return true;
        var types = dt.types;
        if (!types) return false;
        for (var i = 0; i < types.length; i++) {
            if (types[i] === 'Files') return true;
        }
        return false;
    }

    form.addEventListener('dragover', function (event) {
        if (!attachmentsSupported || busy) return;
        event.preventDefault();
        if (event.dataTransfer) event.dataTransfer.dropEffect = 'copy';
        if (draggingFiles(event)) form.classList.add('ai-chat-composer-dragover');
    });

    form.addEventListener('dragleave', function (event) {
        if (!event.relatedTarget || !form.contains(event.relatedTarget)) form.classList.remove('ai-chat-composer-dragover');
    });

    form.addEventListener('drop', function (event) {
        form.classList.remove('ai-chat-composer-dragover');
        if (!attachmentsSupported || busy || !event.dataTransfer) return;
        if (!event.dataTransfer.files || event.dataTransfer.files.length === 0) return;
        event.preventDefault();
        addFiles(event.dataTransfer.files);
    });

    document.querySelectorAll('.ai-chat-chip').forEach(function (chip) {
        chip.addEventListener('click', function () {
            var prompt = chip.getAttribute('data-prompt') || '';
            if (!prompt || busy) return;
            input.value = prompt;
            updateCounter();
            autoGrow();
            input.focus();
        });
    });

    if (clearButton) {
        clearButton.addEventListener('click', function () {
            if (busy) return;
            if (!window.confirm('Clear this chat? This removes the conversation from this browser session.')) return;
            if (!tokenInput) return;

            clearButton.disabled = true;
            var body = new FormData();
            body.append('__RequestVerificationToken', tokenInput.value);

            fetch(clearUrl, {
                method: 'POST',
                body: body,
                credentials: 'same-origin',
                headers: { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' }
            })
                .then(readJson)
                .then(function (result) {
                    if (!result.ok || !result.data || result.data.success !== true) {
                        throw new Error('clear failed');
                    }
                    Array.prototype.slice.call(log.querySelectorAll('.ai-chat-row')).forEach(removeRow);
                    setEmptyVisible(true);
                    ['aiDraftCard', 'aiSupplyDraftCard', 'aiActionDraftCard', 'aiAgentDraftCard'].forEach(function (cardId) {
                        var draftCard = document.getElementById(cardId);
                        if (draftCard && draftCard.parentNode) draftCard.parentNode.removeChild(draftCard);
                    });
                    revokeObjectUrls();
                    clearButton.disabled = true;
                    if (window.showToast) window.showToast('Chat cleared.', 'success');
                })
                .catch(function () {
                    clearButton.disabled = rowCount() === 0;
                    if (window.showToast) window.showToast('Could not clear the chat. Please try again.', 'danger');
                });
        });
    }

    // When a server-rendered draft card is waiting for confirmation, bring it into view after reload
    // (useful inside the floating assistant panel, where the chat column can scroll).
    var pendingDraftCard = document.getElementById('aiDraftCard') || document.getElementById('aiSupplyDraftCard') || document.getElementById('aiActionDraftCard') || document.getElementById('aiAgentDraftCard');
    if (pendingDraftCard && typeof pendingDraftCard.scrollIntoView === 'function') {
        try { pendingDraftCard.scrollIntoView({ block: 'nearest' }); } catch (e) { }
    }

    renderPending();
    updateCounter();
    autoGrow();
})();
