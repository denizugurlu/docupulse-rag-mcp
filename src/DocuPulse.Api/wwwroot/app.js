(() => {
  'use strict';

  const API_KEY_STORAGE = 'docupulse_write_api_key';

  const state = {
    documents: [],
    selectedFile: null,
    activeDocument: null, // { id, fileName }
    pendingDeleteId: null,
    activeStreamController: null,
    pollTimerId: null,
    chatHistory: [], // [{ role: 'user' | 'assistant', content: string }]
    apiKey: localStorage.getItem(API_KEY_STORAGE) || ''
  };

  const el = {
    appShell: document.getElementById('appShell'),
    railBackdrop: document.getElementById('railBackdrop'),
    libraryRail: document.getElementById('libraryRail'),
    collapseRailBtn: document.getElementById('collapseRailBtn'),
    expandRailBtn: document.getElementById('expandRailBtn'),

    uploadForm: document.getElementById('uploadForm'),
    dropZone: document.getElementById('dropZone'),
    dropZoneLabel: document.getElementById('dropZoneLabel'),
    fileInput: document.getElementById('fileInput'),
    uploadConfirm: document.getElementById('uploadConfirm'),
    selectedFileName: document.getElementById('selectedFileName'),
    selectedFileSize: document.getElementById('selectedFileSize'),
    tagsInput: document.getElementById('tagsInput'),
    cancelUploadBtn: document.getElementById('cancelUploadBtn'),
    uploadBtn: document.getElementById('uploadBtn'),
    uploadBtnText: document.getElementById('uploadBtnText'),
    uploadFeedback: document.getElementById('uploadFeedback'),

    docsCountLabel: document.getElementById('docsCountLabel'),
    documentsList: document.getElementById('documentsList'),

    healthBtn: document.getElementById('healthBtn'),
    healthDot: document.getElementById('healthDot'),
    healthText: document.getElementById('healthText'),
    headerHealthBtn: document.getElementById('headerHealthBtn'),
    headerHealthDot: document.getElementById('headerHealthDot'),
    healthDetails: document.getElementById('healthDetails'),

    scopeIndicator: document.getElementById('scopeIndicator'),
    scopeText: document.getElementById('scopeText'),
    clearScopeBtn: document.getElementById('clearScopeBtn'),
    activeTagBadge: document.getElementById('activeTagBadge'),
    newChatBtn: document.getElementById('newChatBtn'),

    chatStream: document.getElementById('chatStream'),
    emptyState: document.getElementById('emptyState'),
    messageList: document.getElementById('messageList'),
    chatForm: document.getElementById('chatForm'),
    chatInput: document.getElementById('chatInput'),
    composerHint: document.getElementById('composerHint'),
    sendBtn: document.getElementById('sendBtn'),
    stopBtn: document.getElementById('stopBtn'),

    openInspectorBtn: document.getElementById('openInspectorBtn'),
    closeInspectorBtn: document.getElementById('closeInspectorBtn'),
    inspectorDrawer: document.getElementById('inspectorDrawer'),
    inspectorBackdrop: document.getElementById('inspectorBackdrop'),
    topKSelect: document.getElementById('topKSelect'),
    tagFilterInput: document.getElementById('tagFilterInput'),
    searchForm: document.getElementById('searchForm'),
    searchInput: document.getElementById('searchInput'),
    searchBtn: document.getElementById('searchBtn'),
    searchMeta: document.getElementById('searchMeta'),
    searchResults: document.getElementById('searchResults'),
    apiKeyInput: document.getElementById('apiKeyInput'),
    apiKeySaveBtn: document.getElementById('apiKeySaveBtn'),

    toastStack: document.getElementById('toastStack')
  };

  // Utilities
  function escapeHtml(value) {
    return String(value ?? '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function formatBytes(bytes) {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  function formatDuration(ms) {
    if (ms < 1000) return `${ms} ms`;
    return `${(ms / 1000).toFixed(1)} sn`;
  }

  function showToast(message) {
    const node = document.createElement('div');
    node.className = 'toast';
    node.textContent = message;
    el.toastStack.appendChild(node);
    setTimeout(() => node.remove(), 3200);
  }

  function writeHeaders(extra = {}) {
    const headers = { ...extra };
    if (state.apiKey.trim()) {
      headers['X-Api-Key'] = state.apiKey.trim();
    }
    return headers;
  }

  function formatAnswerHtml(rawText) {
    const normalized = String(rawText ?? '').replace(/&gt;/g, '>');
    const escaped = escapeHtml(normalized);
    const withCode = escaped.replace(/`([^`]+)`/g, '<code>$1</code>');
    const withBold = withCode.replace(/\*\*([^*\n]+)\*\*/g, '<strong>$1</strong>');
    const withItalic = withBold.replace(/(^|[^*])\*([^*\n]+)\*(?!\*)/g, '$1<em>$2</em>');
    return withItalic.replace(
      /\[([^\]\n]+?\.(?:pdf|md)[^\]\n]*)\]/gi,
      '<span class="inline-cite">[$1]</span>'
    );
  }

  function isMobileViewport() {
    return window.matchMedia('(max-width: 860px)').matches;
  }

  function autoResizeTextarea() {
    el.chatInput.style.height = 'auto';
    el.chatInput.style.height = `${Math.min(el.chatInput.scrollHeight, 160)}px`;
  }

  // Rail & Drawer Navigation
  function syncMobileRailA11y() {
    if (isMobileViewport()) {
      const isOpen = el.appShell.classList.contains('mobile-rail-open');
      el.libraryRail.inert = !isOpen;
      el.libraryRail.setAttribute('aria-hidden', String(!isOpen));
    } else {
      el.libraryRail.inert = false;
      el.libraryRail.removeAttribute('aria-hidden');
    }
  }

  function closeMobileRail() {
    el.appShell.classList.remove('mobile-rail-open');
    el.railBackdrop.classList.add('hidden');
    syncMobileRailA11y();
  }

  function openInspector() {
    closeMobileRail();
    el.appShell.inert = true;
    el.inspectorDrawer.classList.add('is-open');
    el.inspectorDrawer.setAttribute('aria-hidden', 'false');
    el.inspectorBackdrop.classList.remove('hidden');
    el.searchInput.focus();
  }

  function closeInspector() {
    const wasOpen = el.inspectorDrawer.classList.contains('is-open');
    el.inspectorDrawer.classList.remove('is-open');
    el.inspectorDrawer.setAttribute('aria-hidden', 'true');
    el.inspectorBackdrop.classList.add('hidden');
    el.appShell.inert = false;
    if (wasOpen) {
      el.openInspectorBtn.focus();
    }
  }

  // 1. Health Status
  async function loadHealth() {
    el.healthDot.className = 'status-dot status-pending';
    el.headerHealthDot.className = 'status-dot status-pending';
    el.healthText.textContent = 'Kontrol ediliyor...';
    el.headerHealthBtn.title = 'Sistem durumu kontrol ediliyor...';

    try {
      const response = await fetch('/health');
      const data = await response.json();
      const healthy = response.ok && data.status === 'Healthy';

      const dotClass = `status-dot ${healthy ? 'status-ok' : 'status-error'}`;
      const summary = healthy ? 'Sistem hazır' : 'Bağlantı sorunu var';

      el.healthDot.className = dotClass;
      el.headerHealthDot.className = dotClass;
      el.healthText.textContent = summary;
      el.headerHealthBtn.title = `${summary} (yenilemek için tıkla)`;

      if (Array.isArray(data.checks)) {
        el.healthDetails.innerHTML = data.checks
          .map((c) => `${escapeHtml(c.name)}: ${escapeHtml(c.status)} (${Math.round(c.durationMs)} ms)`)
          .join('<br />');
      } else {
        el.healthDetails.textContent = `Durum: ${data.status || 'Bilinmiyor'}`;
      }
    } catch {
      el.healthDot.className = 'status-dot status-error';
      el.headerHealthDot.className = 'status-dot status-error';
      el.healthText.textContent = 'API ulaşılamıyor';
      el.headerHealthBtn.title = 'API ulaşılamıyor';
      el.healthDetails.textContent = 'Sunucu bağlantısı kurulamadı. DocuPulse.Api çalışıyor mu?';
    }
  }

  // 2. Document Library
  async function loadDocuments() {
    try {
      const response = await fetch('/api/documents');
      if (!response.ok) throw new Error(`HTTP ${response.status}`);

      const docs = await response.json();
      state.documents = Array.isArray(docs) ? docs : [];

      if (state.activeDocument && !state.documents.some((d) => d.id === state.activeDocument.id)) {
        state.activeDocument = null;
      }

      updateScopeUI();
      renderDocuments();
      syncProcessingPoll();
    } catch (err) {
      el.docsCountLabel.textContent = 'Hata';
      el.documentsList.innerHTML = `<div class="doc-empty">Belgeler yüklenemedi (${escapeHtml(err.message)}).</div>`;
    }
  }

  function syncProcessingPoll() {
    const hasProcessing = state.documents.some(
      (d) => String(d.status || '').toLowerCase() === 'processing'
    );

    if (hasProcessing && !state.pollTimerId) {
      state.pollTimerId = window.setInterval(loadDocuments, 1500);
    } else if (!hasProcessing && state.pollTimerId) {
      window.clearInterval(state.pollTimerId);
      state.pollTimerId = null;
    }
  }

  function updateScopeUI() {
    if (state.activeDocument) {
      el.scopeIndicator.classList.add('is-scoped');
      el.scopeText.textContent = state.activeDocument.fileName;
      el.clearScopeBtn.classList.remove('hidden');
      el.composerHint.textContent = `Yalnızca "${state.activeDocument.fileName}" içinde aranıyor`;
    } else {
      el.scopeIndicator.classList.remove('is-scoped');
      el.scopeText.textContent =
        state.documents.length > 0
          ? `Tüm belgeler (${state.documents.length})`
          : 'Henüz belge yok';
      el.clearScopeBtn.classList.add('hidden');
      el.composerHint.textContent = 'Enter ile gönder · Shift+Enter yeni satır';
    }

    const activeTag = el.tagFilterInput.value.trim();
    if (activeTag) {
      el.activeTagBadge.textContent = `#${activeTag}`;
      el.activeTagBadge.classList.remove('hidden');
    } else {
      el.activeTagBadge.classList.add('hidden');
    }
  }

  function renderDocuments() {
    const count = state.documents.length;
    el.docsCountLabel.textContent = `${count} belge`;

    if (count === 0) {
      el.documentsList.innerHTML =
        '<div class="doc-empty">Kütüphanen boş. Yukarıdan bir PDF veya Markdown dosyası sürükleyip bırakabilirsin.</div>';
      return;
    }

    el.documentsList.innerHTML = state.documents
      .map((doc) => {
        const isActive = state.activeDocument?.id === doc.id;
        const isConfirming = state.pendingDeleteId === doc.id;
        const ext = doc.fileName.toLowerCase().endsWith('.pdf') ? 'PDF' : 'MD';
        const statusLower = String(doc.status || 'Ready').toLowerCase();
        const statusMeta =
          statusLower === 'processing'
            ? '<span class="doc-status-processing">İşleniyor...</span>'
            : statusLower === 'failed'
              ? '<span class="doc-status-failed">Hata</span>'
              : `<span>${doc.chunkCount} parça</span>`;

        return `
          <div class="doc-row ${isActive ? 'is-active' : ''}" role="listitem">
            <div class="doc-row-main">
              <button class="doc-select-btn" type="button" data-action="scope" data-id="${escapeHtml(doc.id)}" title="${escapeHtml(doc.fileName)}">
                <span class="doc-active-dot" aria-hidden="true"></span>
                <span class="doc-title">${escapeHtml(doc.fileName)}</span>
              </button>
              <button class="doc-delete-trigger" type="button" data-action="ask-delete" data-id="${escapeHtml(doc.id)}" title="Belgeyi sil" aria-label="${escapeHtml(doc.fileName)} sil">
                <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round">
                  <polyline points="3 6 5 6 21 6"></polyline>
                  <path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6"></path>
                  <path d="M10 11v6"></path>
                  <path d="M14 11v6"></path>
                </svg>
              </button>
            </div>
            <div class="doc-sub">
              <span>${ext}</span>
              ${statusMeta}
              <span>${formatBytes(doc.fileSizeBytes)}</span>
            </div>
            ${
              isConfirming
                ? `
                  <div class="doc-confirm-delete">
                    <span>Silinsin mi?</span>
                    <div class="doc-confirm-btns">
                      <button class="btn btn-ghost btn-sm" type="button" data-action="cancel-delete">İptal</button>
                      <button class="btn-danger-sm" type="button" data-action="confirm-delete" data-id="${escapeHtml(doc.id)}" data-name="${escapeHtml(doc.fileName)}">Sil</button>
                    </div>
                  </div>
                `
                : ''
            }
          </div>
        `;
      })
      .join('');
  }

  async function confirmDeleteDocument(id, fileName) {
    state.pendingDeleteId = null;
    try {
      const response = await fetch(`/api/documents/${encodeURIComponent(id)}`, {
        method: 'DELETE',
        headers: writeHeaders()
      });

      if (!response.ok) {
        const problem = await response.json().catch(() => ({}));
        throw new Error(problem.detail || `Silme başarısız (HTTP ${response.status})`);
      }

      showToast(`"${fileName}" silindi.`);
      await loadDocuments();
    } catch (err) {
      showToast(err.message);
      renderDocuments();
    }
  }

  // 3. Upload Flow (Inline Progressive Confirm)
  function stageFile(file) {
    state.selectedFile = file || null;
    el.uploadFeedback.classList.add('hidden');

    if (state.selectedFile) {
      el.selectedFileName.textContent = state.selectedFile.name;
      el.selectedFileSize.textContent = formatBytes(state.selectedFile.size);
      el.uploadConfirm.classList.remove('hidden');
      el.dropZoneLabel.textContent = 'Başka dosya seç';
    } else {
      el.uploadConfirm.classList.add('hidden');
      el.dropZoneLabel.textContent = 'Belge ekle (PDF / MD)';
      el.fileInput.value = '';
      el.tagsInput.value = '';
    }
  }

  function showUploadNotice(kind, text) {
    el.uploadFeedback.className = `inline-notice is-${kind}`;
    el.uploadFeedback.textContent = text;
  }

  async function handleUpload(event) {
    event.preventDefault();
    if (!state.selectedFile) return;

    const formData = new FormData();
    formData.append('file', state.selectedFile);
    if (el.tagsInput.value.trim()) {
      formData.append('tags', el.tagsInput.value.trim());
    }

    el.uploadBtn.disabled = true;
    el.uploadBtnText.textContent = 'İndeksleniyor...';

    try {
      const response = await fetch('/api/documents', {
        method: 'POST',
        headers: writeHeaders(),
        body: formData
      });

      const data = await response.json().catch(() => ({}));
      if (!response.ok) {
        showUploadNotice('error', data.detail || `Yüklenemedi (HTTP ${response.status})`);
        return;
      }

      if (data.alreadyExists) {
        showUploadNotice('warning', `"${data.fileName}" zaten kütüphanende mevcut.`);
      } else if (response.status === 202 || String(data.status || '').toLowerCase() === 'processing') {
        showUploadNotice('success', `"${data.fileName}" kuyruğa alındı; arka planda indeksleniyor.`);
      } else {
        showUploadNotice('success', `"${data.fileName}" eklendi (${data.chunkCount} parça).`);
      }

      stageFile(null);
      await loadDocuments();
    } catch (err) {
      showUploadNotice('error', `Bağlantı hatası: ${err.message}`);
    } finally {
      el.uploadBtn.disabled = false;
      el.uploadBtnText.textContent = 'İndeksle';
    }
  }

  // 4. Streaming Grounded Chat
  function currentFilters() {
    return {
      topK: parseInt(el.topKSelect.value, 10) || 5,
      documentFilter: state.activeDocument ? state.activeDocument.id : null,
      tagFilter: el.tagFilterInput.value.trim() || null
    };
  }

  function scrollChatToBottom() {
    el.chatStream.scrollTop = el.chatStream.scrollHeight;
  }

  function appendUserTurn(question) {
    el.emptyState.classList.add('hidden');
    el.newChatBtn.classList.remove('hidden');

    const turn = document.createElement('div');
    turn.className = 'turn-user';
    turn.textContent = question;
    el.messageList.appendChild(turn);
    scrollChatToBottom();
  }

  function createAssistantTurn() {
    const article = document.createElement('article');
    article.className = 'turn-assistant';

    const refusalBanner = document.createElement('div');
    refusalBanner.className = 'refusal-banner hidden';
    refusalBanner.textContent = 'Belgelerde yeterli kanıt bulunamadı';

    const prose = document.createElement('div');
    prose.className = 'answer-prose';
    prose.innerHTML = '<span class="stream-caret" aria-hidden="true"></span>';

    const sources = document.createElement('div');
    sources.className = 'sources-section hidden';

    const footer = document.createElement('div');
    footer.className = 'turn-footer hidden';

    const techPanel = document.createElement('div');
    techPanel.className = 'tech-details-panel hidden';

    article.appendChild(refusalBanner);
    article.appendChild(prose);
    article.appendChild(sources);
    article.appendChild(footer);
    article.appendChild(techPanel);
    el.messageList.appendChild(article);
    scrollChatToBottom();

    return { article, refusalBanner, prose, sources, footer, techPanel, citations: [] };
  }

  function normalizeForMatch(text) {
    return String(text ?? '')
      .replace(/&gt;/g, '>')
      .toLocaleLowerCase('tr-TR')
      .replace(/[^a-z0-9çğıöşü._-]+/g, ' ')
      .trim();
  }

  function filterCitedSources(fullText, retrievedCitations) {
    if (!Array.isArray(retrievedCitations) || retrievedCitations.length === 0) {
      return [];
    }

    // Deduplicate identical file + section labels
    const seen = new Set();
    const unique = retrievedCitations.filter((c) => {
      const loc = c.pageNumber ? `s. ${c.pageNumber}` : c.sectionTitle || `parça #${c.chunkIndex}`;
      const key = `${c.fileName}::${loc}`;
      if (seen.has(key)) return false;
      seen.add(key);
      return true;
    });

    const normalizedAnswer = String(fullText ?? '').replace(/&gt;/g, '>');
    const bracketMatches = Array.from(
      normalizedAnswer.matchAll(/\[([^\]\n]+?\.(?:pdf|md)[^\]\n]*)\]/gi),
      (m) => m[1]
    );

    if (bracketMatches.length === 0) {
      return unique.slice(0, 1);
    }

    const normBrackets = bracketMatches.map(normalizeForMatch);
    const matched = [];
    const matchedFileNames = new Set();

    // Pass 1: Match both fileName AND specific page / section words
    for (const c of unique) {
      const normFile = normalizeForMatch(c.fileName);
      const fileBrackets = normBrackets.filter((b) => b.includes(normFile));
      if (fileBrackets.length === 0) continue;

      matchedFileNames.add(normFile);

      let locationMatched = false;
      if (c.pageNumber) {
        const pageStr = String(c.pageNumber);
        locationMatched = fileBrackets.some(
          (b) => b.includes(`s ${pageStr}`) || b.includes(`sayfa ${pageStr}`) || b.includes(`p ${pageStr}`)
        );
      } else if (c.sectionTitle) {
        const leaf = c.sectionTitle.split('>').pop().trim();
        const keywords = normalizeForMatch(leaf)
          .split(' ')
          .filter((w) => w.length >= 4 && w !== 've' && w !== 'ile' && w !== 'için');

        if (keywords.length > 0) {
          locationMatched = fileBrackets.some((b) => {
            const hits = keywords.filter((kw) => b.includes(kw)).length;
            return hits >= Math.ceil(keywords.length * 0.5);
          });
        }
      }

      if (locationMatched) {
        matched.push(c);
      }
    }

    // Pass 2: If a fileName was cited in brackets but no section keywords matched, keep its top-ranked chunk
    for (const normFile of matchedFileNames) {
      const alreadyHasFile = matched.some((c) => normalizeForMatch(c.fileName) === normFile);
      if (!alreadyHasFile) {
        const bestForFile = unique.find((c) => normalizeForMatch(c.fileName) === normFile);
        if (bestForFile) matched.push(bestForFile);
      }
    }

    return matched.length > 0 ? matched : unique.slice(0, 1);
  }

  function renderSources(container, citations, fullText) {
    const cited = filterCitedSources(fullText, citations);
    if (cited.length === 0) {
      container.classList.add('hidden');
      container.innerHTML = '';
      return;
    }

    const chipsHtml = cited
      .map((c, idx) => {
        const rawLoc = c.pageNumber
          ? `Sayfa ${c.pageNumber}`
          : c.sectionTitle
            ? c.sectionTitle.split('>').pop().trim()
            : `Parça #${c.chunkIndex}`;

        return `
          <button class="source-chip" type="button" aria-expanded="false" data-cite-idx="${idx}" title="${escapeHtml(`${c.fileName} — ${c.sectionTitle || rawLoc}`)}">
            <span class="source-chip-file">${escapeHtml(c.fileName)}</span>
            <span class="source-chip-loc">${escapeHtml(rawLoc)}</span>
          </button>
        `;
      })
      .join('');

    container.innerHTML = `
      <span class="sources-label">Kaynaklar</span>
      <div class="sources-chips">${chipsHtml}</div>
      <div class="source-detail-card hidden"></div>
    `;
    container.classList.remove('hidden');

    const detailBox = container.querySelector('.source-detail-card');
    const chips = Array.from(container.querySelectorAll('.source-chip'));

    chips.forEach((chip, idx) => {
      chip.addEventListener('click', () => {
        const isAlreadyOpen = chip.getAttribute('aria-expanded') === 'true';
        chips.forEach((b) => b.setAttribute('aria-expanded', 'false'));

        if (isAlreadyOpen) {
          detailBox.classList.add('hidden');
          detailBox.innerHTML = '';
          return;
        }

        const c = cited[idx];
        chip.setAttribute('aria-expanded', 'true');
        const fullLocation = c.pageNumber
          ? `Sayfa ${c.pageNumber}`
          : c.sectionTitle
            ? c.sectionTitle
            : `Parça #${c.chunkIndex}`;

        const inLibrary = state.documents.some((d) => d.id === c.documentId);
        const scopeActionHtml = inLibrary
          ? `<button class="source-scope-link" type="button" data-scope-doc-id="${escapeHtml(c.documentId)}">Yalnızca bu belgede sor</button>`
          : '';

        detailBox.innerHTML = `
          <div class="source-detail-head">
            <span class="source-detail-file">${escapeHtml(c.fileName)}</span>
            <span>Parça #${c.chunkIndex}</span>
          </div>
          <div class="source-detail-path">${escapeHtml(fullLocation)}</div>
          <div class="source-detail-meta">
            <span>Belge kimliği: ${escapeHtml(String(c.documentId || '').slice(0, 8))}</span>
            ${scopeActionHtml}
          </div>
        `;
        detailBox.classList.remove('hidden');

        const scopeBtn = detailBox.querySelector('.source-scope-link');
        if (scopeBtn) {
          scopeBtn.addEventListener('click', () => {
            const doc = state.documents.find((d) => d.id === c.documentId);
            if (doc) {
              state.activeDocument = { id: doc.id, fileName: doc.fileName };
              updateScopeUI();
              renderDocuments();
              showToast(`Arama kapsamı "${doc.fileName}" olarak ayarlandı.`);
            }
          });
        }
      });
    });
  }

  function renderTurnFooter(ui, meta) {
    if (meta.refused) {
      ui.article.classList.add('is-refused');
      ui.refusalBanner.classList.remove('hidden');
    }

    const cacheHtml = meta.cacheHit ? '<span class="cache-tag">Önbellekten</span>' : '';
    const duration = formatDuration(meta.latencyMs ?? 0);

    ui.footer.innerHTML = `
      <span class="turn-status">
        ${cacheHtml}
        <span>${escapeHtml(duration)}</span>
      </span>
      <button class="details-toggle" type="button" aria-expanded="false">Teknik detaylar</button>
    `;
    ui.footer.classList.remove('hidden');

    const topRrf =
      ui.citations.length > 0
        ? `RRF: ${Number(ui.citations[0].rrfScore || 0).toFixed(4)}`
        : 'Eşleşme yok';

    const tokensText =
      meta.promptTokens != null || meta.completionTokens != null
        ? `${meta.promptTokens ?? 0} in / ${meta.completionTokens ?? 0} out tok`
        : '0 tok';

    const traceBtn = meta.traceId
      ? `<button class="trace-copy-btn" type="button" data-trace="${escapeHtml(meta.traceId)}" title="Aspire Dashboard için TraceId kopyala">Trace: ${escapeHtml(meta.traceId.slice(0, 12))}</button>`
      : '';

    const retrievedListHtml =
      ui.citations.length > 0
        ? `
          <div class="tech-retrieved">
            <span class="tech-retrieved-title">LLM'e gönderilen tüm parçalar (Top-${ui.citations.length}):</span>
            ${ui.citations
              .map((c, i) => {
                const loc = c.pageNumber
                  ? `s. ${c.pageNumber}`
                  : c.sectionTitle
                    ? c.sectionTitle.split('>').pop().trim()
                    : `parça #${c.chunkIndex}`;
                return `<span class="tech-retrieved-row">#${i + 1} ${escapeHtml(c.fileName)} · ${escapeHtml(loc)} (RRF ${Number(c.rrfScore || 0).toFixed(4)})</span>`;
              })
              .join('')}
          </div>
        `
        : '';

    const rewrittenHtml = meta.rewrittenQuery
      ? `
        <div class="tech-retrieved">
          <span class="tech-retrieved-title">Bağlama göre yeniden yazılan sorgu:</span>
          <span class="tech-retrieved-row">${escapeHtml(meta.rewrittenQuery)}</span>
        </div>
      `
      : '';

    ui.techPanel.innerHTML = `
      <div class="tech-metrics-row">
        <span>${meta.cacheHit ? 'Cache HIT' : 'Cache MISS'}</span>
        <span>${escapeHtml(meta.model || '')}</span>
        <span>${escapeHtml(tokensText)}</span>
        <span>${escapeHtml(topRrf)}</span>
        ${traceBtn}
      </div>
      ${rewrittenHtml}
      ${retrievedListHtml}
    `;

    const toggleBtn = ui.footer.querySelector('.details-toggle');
    toggleBtn.addEventListener('click', () => {
      const opening = ui.techPanel.classList.contains('hidden');
      ui.techPanel.classList.toggle('hidden', !opening);
      toggleBtn.setAttribute('aria-expanded', String(opening));
      toggleBtn.textContent = opening ? 'Detayları gizle' : 'Teknik detaylar';
    });
  }

  async function askQuestion(question) {
    const trimmed = question.trim();
    if (!trimmed || state.activeStreamController) return;

    appendUserTurn(trimmed);
    const ui = createAssistantTurn();
    let fullText = '';
    let hasStreamError = false;

    const controller = new AbortController();
    state.activeStreamController = controller;
    el.sendBtn.disabled = true;
    el.stopBtn.classList.remove('hidden');

    const { topK, documentFilter, tagFilter } = currentFilters();
    const historyToSend = state.chatHistory.slice(-6);

    try {
      const response = await fetch('/api/chat/stream', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          question: trimmed,
          topK,
          documentFilter,
          tagFilter,
          history: historyToSend.length > 0 ? historyToSend : null
        }),
        signal: controller.signal
      });

      if (!response.ok || !response.body) {
        const errText = await response.text().catch(() => '');
        ui.prose.innerHTML = `<div class="inline-notice is-error">Yanıt alınamadı (HTTP ${response.status}). ${escapeHtml(errText)}</div>`;
        return;
      }

      const reader = response.body.getReader();
      const decoder = new TextDecoder('utf-8');
      let buffer = '';

      while (true) {
        const { value, done } = await reader.read();
        if (done) break;

        buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, '\n');

        let splitIndex = buffer.indexOf('\n\n');
        while (splitIndex !== -1) {
          const block = buffer.slice(0, splitIndex).trim();
          buffer = buffer.slice(splitIndex + 2);
          if (block) handleSseBlock(block);
          splitIndex = buffer.indexOf('\n\n');
        }
      }

      if (buffer.trim()) handleSseBlock(buffer.trim());

      if (!hasStreamError) {
        ui.prose.innerHTML = fullText
          ? formatAnswerHtml(fullText)
          : '<span class="doc-empty">Yanıt üretilemedi.</span>';

        if (fullText) {
          state.chatHistory.push(
            { role: 'user', content: trimmed },
            { role: 'assistant', content: fullText }
          );
          if (state.chatHistory.length > 6) {
            state.chatHistory = state.chatHistory.slice(-6);
          }
        }
      }
    } catch (err) {
      if (err.name === 'AbortError') {
        ui.prose.innerHTML = fullText
          ? `${formatAnswerHtml(fullText)}\n\n<em>(Yanıt durduruldu.)</em>`
          : '<em>Yanıt durduruldu.</em>';
      } else {
        ui.prose.innerHTML = `<div class="inline-notice is-error">Bağlantı kesildi: ${escapeHtml(err.message)}</div>`;
      }
    } finally {
      state.activeStreamController = null;
      el.sendBtn.disabled = false;
      el.stopBtn.classList.add('hidden');
      scrollChatToBottom();
    }

    function handleSseBlock(block) {
      let eventName = 'message';
      const dataLines = [];

      for (const line of block.split('\n')) {
        if (line.startsWith('event:')) eventName = line.slice(6).trim();
        else if (line.startsWith('data:')) dataLines.push(line.slice(5).trim());
      }

      if (dataLines.length === 0) return;

      let payload;
      try {
        payload = JSON.parse(dataLines.join('\n'));
      } catch {
        return;
      }

      if (eventName === 'token') {
        fullText += payload.text || '';
        ui.prose.innerHTML = `${formatAnswerHtml(fullText)}<span class="stream-caret" aria-hidden="true"></span>`;
        scrollChatToBottom();
      } else if (eventName === 'citations') {
        ui.citations = Array.isArray(payload) ? payload : [];
        renderSources(ui.sources, ui.citations, fullText);
      } else if (eventName === 'done') {
        ui.prose.innerHTML = formatAnswerHtml(fullText);
        if (payload.refused) {
          ui.sources.classList.add('hidden');
          ui.sources.innerHTML = '';
        }
        renderTurnFooter(ui, payload);
      } else if (eventName === 'error') {
        hasStreamError = true;
        ui.prose.innerHTML = `<div class="inline-notice is-error">${escapeHtml(payload.message || 'Beklenmeyen hata.')}</div>`;
      }
    }
  }

  // 5. On-Demand Hybrid Search inside Technical Inspector
  async function handleInspectorSearch(event) {
    event.preventDefault();
    const query = el.searchInput.value.trim();
    if (!query) return;

    const { topK, documentFilter, tagFilter } = currentFilters();
    el.searchBtn.disabled = true;
    el.searchMeta.classList.add('hidden');
    el.searchResults.innerHTML = '<div class="doc-empty">Aranıyor...</div>';

    const t0 = performance.now();

    try {
      const response = await fetch('/api/search', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ query, topK, documentFilter, tagFilter })
      });

      const data = await response.json().catch(() => ({}));
      const ms = Math.round(performance.now() - t0);

      if (!response.ok) {
        el.searchResults.innerHTML = `<div class="inline-notice is-error">${escapeHtml(data.detail || `Arama başarısız (HTTP ${response.status})`)}</div>`;
        return;
      }

      el.searchMeta.textContent = `${data.returnedCount} parça · ${data.embeddingModel} · ${ms} ms`;
      el.searchMeta.classList.remove('hidden');

      if (!Array.isArray(data.results) || data.results.length === 0) {
        el.searchResults.innerHTML = '<div class="doc-empty">Eşleşen parça bulunamadı.</div>';
        return;
      }

      el.searchResults.innerHTML = data.results
        .map((r, i) => {
          const loc = r.pageNumber
            ? `Sayfa ${r.pageNumber}`
            : r.sectionTitle
              ? r.sectionTitle.split('>').pop().trim()
              : '';
          return `
            <div class="result-item">
              <div class="result-head">
                <span class="result-file">#${i + 1} · ${escapeHtml(r.fileName)} (#${r.chunkIndex})</span>
              </div>
              ${loc ? `<div class="result-section">${escapeHtml(loc)}</div>` : ''}
              <div class="result-scores">
                <span>Cosine ${Number(r.cosineSimilarity || 0).toFixed(3)}</span>
                <span>FTS ${Number(r.ftsRankScore || 0).toFixed(4)}</span>
                <span class="result-rrf">RRF ${Number(r.rrfScore || 0).toFixed(5)}</span>
              </div>
              <pre class="result-snippet">${escapeHtml(r.content)}</pre>
            </div>
          `;
        })
        .join('');
    } catch (err) {
      el.searchResults.innerHTML = `<div class="inline-notice is-error">${escapeHtml(err.message)}</div>`;
    } finally {
      el.searchBtn.disabled = false;
    }
  }

  // Event Bindings
  el.collapseRailBtn.addEventListener('click', () => {
    if (isMobileViewport()) {
      closeMobileRail();
    } else {
      el.appShell.classList.add('rail-collapsed');
    }
  });

  el.expandRailBtn.addEventListener('click', () => {
    if (isMobileViewport()) {
      el.appShell.classList.add('mobile-rail-open');
      el.railBackdrop.classList.remove('hidden');
      syncMobileRailA11y();
    } else {
      el.appShell.classList.remove('rail-collapsed');
    }
  });

  window.addEventListener('resize', syncMobileRailA11y);

  el.railBackdrop.addEventListener('click', closeMobileRail);

  el.openInspectorBtn.addEventListener('click', openInspector);
  el.closeInspectorBtn.addEventListener('click', closeInspector);
  el.inspectorBackdrop.addEventListener('click', closeInspector);

  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') {
      closeInspector();
      closeMobileRail();
    }
  });

  // Upload & Drag/Drop (works anywhere on library rail)
  el.fileInput.addEventListener('change', () => stageFile(el.fileInput.files?.[0]));
  el.cancelUploadBtn.addEventListener('click', () => stageFile(null));
  el.uploadForm.addEventListener('submit', handleUpload);

  ['dragenter', 'dragover'].forEach((evt) => {
    el.libraryRail.addEventListener(evt, (e) => {
      e.preventDefault();
      el.dropZone.classList.add('drag-over');
    });
  });
  el.libraryRail.addEventListener('dragleave', (e) => {
    e.preventDefault();
    if (!el.libraryRail.contains(e.relatedTarget)) {
      el.dropZone.classList.remove('drag-over');
    }
  });
  el.libraryRail.addEventListener('drop', (e) => {
    e.preventDefault();
    el.dropZone.classList.remove('drag-over');
    const file = e.dataTransfer?.files?.[0];
    if (file) stageFile(file);
  });

  // Document List Actions
  el.documentsList.addEventListener('click', (e) => {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;

    const action = btn.dataset.action;
    const id = btn.dataset.id;

    if (action === 'scope') {
      if (state.activeDocument?.id === id) {
        state.activeDocument = null;
      } else {
        const doc = state.documents.find((d) => d.id === id);
        if (doc) state.activeDocument = { id: doc.id, fileName: doc.fileName };
      }
      state.pendingDeleteId = null;
      updateScopeUI();
      renderDocuments();
      if (isMobileViewport()) closeMobileRail();
    } else if (action === 'ask-delete') {
      state.pendingDeleteId = state.pendingDeleteId === id ? null : id;
      renderDocuments();
    } else if (action === 'cancel-delete') {
      state.pendingDeleteId = null;
      renderDocuments();
    } else if (action === 'confirm-delete') {
      confirmDeleteDocument(id, btn.dataset.name || 'belge');
    }
  });

  el.clearScopeBtn.addEventListener('click', () => {
    state.activeDocument = null;
    updateScopeUI();
    renderDocuments();
  });

  el.tagFilterInput.addEventListener('input', updateScopeUI);

  // Chat Composer & Suggestions
  el.chatInput.addEventListener('input', autoResizeTextarea);
  el.chatInput.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      el.chatForm.requestSubmit();
    }
  });

  el.chatForm.addEventListener('submit', (e) => {
    e.preventDefault();
    const q = el.chatInput.value;
    if (!q.trim()) return;
    el.chatInput.value = '';
    autoResizeTextarea();
    askQuestion(q);
  });

  el.stopBtn.addEventListener('click', () => state.activeStreamController?.abort());

  el.newChatBtn.addEventListener('click', () => {
    state.activeStreamController?.abort();
    state.chatHistory = [];
    el.messageList.innerHTML = '';
    el.emptyState.classList.remove('hidden');
    el.newChatBtn.classList.add('hidden');
    el.chatInput.focus();
  });

  el.emptyState.addEventListener('click', (e) => {
    const row = e.target.closest('.suggestion-row');
    if (row?.dataset.prompt) askQuestion(row.dataset.prompt);
  });

  el.messageList.addEventListener('click', async (e) => {
    const traceBtn = e.target.closest('.trace-copy-btn');
    if (!traceBtn?.dataset.trace) return;
    try {
      await navigator.clipboard.writeText(traceBtn.dataset.trace);
      showToast('TraceId kopyalandı.');
    } catch {
      showToast(`TraceId: ${traceBtn.dataset.trace}`);
    }
  });

  // Inspector Search & API Key
  el.searchForm.addEventListener('submit', handleInspectorSearch);
  el.healthBtn.addEventListener('click', loadHealth);
  el.headerHealthBtn.addEventListener('click', loadHealth);

  el.apiKeyInput.value = state.apiKey;
  el.apiKeySaveBtn.addEventListener('click', () => {
    state.apiKey = el.apiKeyInput.value.trim();
    localStorage.setItem(API_KEY_STORAGE, state.apiKey);
    showToast(state.apiKey ? 'API Key kaydedildi.' : 'API Key temizlendi.');
  });

  // Boot
  syncMobileRailA11y();
  loadHealth();
  loadDocuments();
})();
