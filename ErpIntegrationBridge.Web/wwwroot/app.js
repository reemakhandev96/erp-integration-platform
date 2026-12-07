(() => {
    "use strict";

    const state = {
        currentStep: 1,
        dashboard: null,
        settings: null,
        selectedReadyDoc: null,
        selectedAuditId: null,
        editingDocNo: null,
        searchQuery: "",
        pollTimer: null
    };

    const $ = (id) => document.getElementById(id);

    function escapeHtml(str) {
        if (str === null || str === undefined) return "";
        return String(str)
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;")
            .replace(/'/g, "&#39;");
    }

    function fmtMoney(val) {
        const num = Number(val) || 0;
        return num.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function todayIso() {
        return new Date().toISOString().slice(0, 10);
    }

    function showToast(msg, type = "info") {
        const box = $("toastContainer");
        const el = document.createElement("div");
        el.className = `toast ${type}`;
        el.textContent = msg;
        box.appendChild(el);
        setTimeout(() => el.remove(), 4200);
    }

    async function apiFetch(url, options = {}) {
        const res = await fetch(url, {
            headers: { "Content-Type": "application/json", ...(options.headers || {}) },
            ...options
        });
        const text = await res.text();
        let data = null;
        try {
            data = text ? JSON.parse(text) : {};
        } catch {
            data = { message: text };
        }
        if (!res.ok) {
            throw new Error(data?.message || `HTTP ${res.status}`);
        }
        return data;
    }

    function goToStep(stepNum) {
        state.currentStep = Number(stepNum);
        document.querySelectorAll(".step-btn").forEach((btn) => {
            btn.classList.toggle("active", Number(btn.dataset.step) === state.currentStep);
        });
        document.querySelectorAll(".step-panel").forEach((panel) => {
            panel.classList.toggle("active", panel.id === `step-${state.currentStep}`);
        });
        updateGuideBanner();
    }

    function updateGuideBanner() {
        if (!state.dashboard) return;
        const { summary } = state.dashboard;
        const guideText = $("guideText");
        const nextBtn = $("btnGuideNext");

        nextBtn.classList.add("hidden");
        nextBtn.onclick = null;

        if (state.currentStep === 1) {
            if (summary.pendingCount > 0 || summary.errorCount > 0) {
                guideText.textContent = `You have ${summary.pendingCount} pending and ${summary.errorCount} error invoice(s). Proceed to Step 2 to validate and fix them.`;
                nextBtn.textContent = "Go to Step 2: Validate & Fix →";
                nextBtn.classList.remove("hidden");
                nextBtn.onclick = () => goToStep(2);
            } else if (summary.validatedCount > 0) {
                guideText.textContent = `${summary.validatedCount} invoice(s) are already validated and ready to send in Step 3.`;
                nextBtn.textContent = "Go to Step 3: Send to ERP →";
                nextBtn.classList.remove("hidden");
                nextBtn.onclick = () => goToStep(3);
            } else {
                guideText.textContent = "Step 1: Fill out the blank form below (or upload a CSV/JSON file) to add an invoice to the queue.";
            }
        } else if (state.currentStep === 2) {
            if (summary.errorCount > 0) {
                guideText.textContent = `${summary.errorCount} invoice(s) failed validation. Fix the highlighted card(s) below and click "Fix & Re-Validate".`;
            } else if (summary.pendingCount > 0) {
                guideText.textContent = `Click "Run Validation Check Now" on the right to check your ${summary.pendingCount} pending invoice(s).`;
            } else if (summary.validatedCount > 0) {
                guideText.textContent = `Great! ${summary.validatedCount} invoice(s) passed validation and are ready to send to Business Central.`;
                nextBtn.textContent = "Go to Step 3: Send to ERP →";
                nextBtn.classList.remove("hidden");
                nextBtn.onclick = () => goToStep(3);
            } else {
                guideText.textContent = "All invoices are already processed. You can add a new invoice in Step 1 or view receipts in Step 4.";
            }
        } else if (state.currentStep === 3) {
            if (summary.validatedCount > 0) {
                guideText.textContent = `${summary.validatedCount} invoice(s) are ready. Preview the JSON on the right, then click "Send All Ready Invoices".`;
            } else {
                guideText.textContent = "No validated invoices waiting to be sent. Check Step 2 to validate/fix invoices, or view completed history in Step 4.";
                nextBtn.textContent = "Go to Step 4: History →";
                nextBtn.classList.remove("hidden");
                nextBtn.onclick = () => goToStep(4);
            }
        } else if (state.currentStep === 4) {
            guideText.textContent = `Showing ${summary.auditLogCount} audit receipt(s) saved in Integration_AuditLog. Click any row to inspect the sent JSON.`;
        }
    }

    async function checkHealth() {
        const pill = $("dbStatusPill");
        const txt = $("dbStatusText");
        try {
            const h = await apiFetch("/api/health");
            pill.classList.remove("error");
            txt.textContent = `Connected: ${h.database}`;
        } catch {
            pill.classList.add("error");
            txt.textContent = "Database disconnected (check Settings)";
        }
    }

    async function loadDashboard() {
        const data = await apiFetch("/api/dashboard");
        state.dashboard = data;
        renderAll();
    }

    async function loadSettings() {
        const s = await apiFetch("/api/settings");
        state.settings = s;
        $("cfgSqlServer").value = s.sqlServer || "";
        $("cfgDatabase").value = s.database || "";
        $("cfgIntegratedSec").checked = !!s.useIntegratedSecurity;
        $("cfgSqlUser").value = s.sqlUsername || "";
        $("cfgSqlPass").value = "";
        $("cfgValProc").value = s.validationProcName || "";
        $("cfgBcMode").value = s.bcTargetMode || "MockLocal";
        $("cfgLineType").value = s.defaultLineType || "";
        $("cfgMockStatus").value = s.mockBcStatusCode || 201;
        $("cfgPollMs").value = s.pollIntervalMs || 3000;
        $("cfgBcUrl").value = s.bcTargetUrl || "";
        $("cfgBcToken").value = "";
        $("cfgCurrency").value = s.defaultCurrencyCode || "";
        $("cfgSeqStep").value = s.lineSequenceStep || 10000;
        $("cfgIncludeDocDate").checked = !!s.includeDocumentDate;

        $("fieldMapContainer").innerHTML = Object.entries(s.payloadFieldMap || {}).map(([k, v]) => `
            <label class="field">
                <span>${escapeHtml(k)}</span>
                <input type="text" class="input js-fmap" data-source-key="${escapeHtml(k)}" value="${escapeHtml(v)}" required />
            </label>
        `).join("");

        toggleSettingsRows();
        $("step3TargetLabel").textContent = s.bcTargetMode === "CustomUrl"
            ? (s.bcTargetUrl || "Custom URL")
            : `Local Business Central Simulator (HTTP ${s.mockBcStatusCode})`;

        startPolling();
    }

    function toggleSettingsRows() {
        $("sqlCredsRow").classList.toggle("hidden", $("cfgIntegratedSec").checked);
        const isCustom = $("cfgBcMode").value === "CustomUrl";
        $("customBcRow").classList.toggle("hidden", !isCustom);
        $("mockBcConfigRow").classList.toggle("hidden", isCustom);
    }

    function startPolling() {
        if (state.pollTimer) clearInterval(state.pollTimer);
        const ms = Math.max(1000, Number(state.settings?.pollIntervalMs) || 3000);
        state.pollTimer = setInterval(async () => {
            if (document.hidden) return;
            try {
                await loadDashboard();
            } catch {
                // ignore transient poll errors
            }
        }, ms);
    }

    function renderAll() {
        if (!state.dashboard) return;
        const { summary, metadata } = state.dashboard;

        $("countPending").textContent = summary.pendingCount;
        $("countError").textContent = summary.errorCount;
        $("countValidated").textContent = summary.validatedCount;
        $("countSynced").textContent = summary.syncedCount;
        $("step1Total").textContent = summary.totalInvoices;
        $("errorSectionCount").textContent = summary.errorCount;
        $("readyListCount").textContent = summary.validatedCount;
        $("auditCountLabel").textContent = summary.auditLogCount;
        $("btnSyncAll").disabled = summary.validatedCount === 0;

        // Datalists from real DB values
        $("glAccountsList").innerHTML = (state.dashboard.masterAccounts || [])
            .map((a) => `<option value="${escapeHtml(a.accountNo)}">${escapeHtml(a.accountNo)} - ${escapeHtml(a.accountName)}</option>`).join("");
        $("customersList").innerHTML = (metadata?.customers || [])
            .map((c) => `<option value="${escapeHtml(c)}"></option>`).join("");
        $("accountTypesList").innerHTML = (metadata?.accountTypes || [])
            .map((t) => `<option value="${escapeHtml(t)}"></option>`).join("");
        $("storedProcsList").innerHTML = (metadata?.storedProcedures || [])
            .map((p) => `<option value="${escapeHtml(p)}"></option>`).join("");

        updateGuideBanner();
        renderStep1Table();
        renderStep2();
        renderStep3();
        renderStep4();
        renderAccountsTable();
    }

    function renderStep1Table() {
        const invoices = state.dashboard?.invoices || [];
        $("btnDeleteAllInvoices").classList.toggle("hidden", invoices.length === 0);
        const tbody = $("step1TableBody");
        if (invoices.length === 0) {
            tbody.innerHTML = `<tr><td colspan="5"><div class="empty-box">No invoices in the database yet. Add one on the left!</div></td></tr>`;
            return;
        }
        tbody.innerHTML = invoices.map((inv) => `
            <tr>
                <td class="doc-strong">${escapeHtml(inv.externalDocNo)}</td>
                <td>${escapeHtml(inv.customerNo)}</td>
                <td class="num">${fmtMoney(inv.totalAmount)}</td>
                <td><span class="badge badge-${escapeHtml(inv.syncStatus)}">${escapeHtml(inv.syncStatus)}</span></td>
                <td class="num">
                    <button class="btn-link js-open-edit" data-doc="${escapeHtml(inv.externalDocNo)}" type="button">Edit</button>
                    <button class="btn-link js-delete-one" data-doc="${escapeHtml(inv.externalDocNo)}" type="button" style="color:var(--danger);margin-left:8px;">Delete</button>
                </td>
            </tr>
        `).join("");
    }

    function renderStep2() {
        const invoices = state.dashboard?.invoices || [];
        const errors = invoices.filter((i) => i.syncStatus === "Error");
        const validAccountsText = (state.dashboard.masterAccounts || []).map((a) => `${a.accountNo} (${a.accountName})`).join(", ");

        const errSection = $("errorCardsSection");
        const errList = $("errorCardsList");
        if (errors.length === 0) {
            errSection.classList.add("hidden");
            errList.innerHTML = "";
        } else {
            errSection.classList.remove("hidden");
            errList.innerHTML = errors.map((inv) => {
                const linesHtml = inv.lines.map((ln) => `
                    <div class="line-row" data-line-id="${ln.lineID}" data-line-no="${ln.lineNo}">
                        <label class="field"><span>Line #</span><input type="text" class="input" value="${ln.lineNo}" disabled /></label>
                        <label class="field"><span>G/L Account</span><input type="text" class="input js-fix-gl" list="glAccountsList" value="${escapeHtml(ln.glAccountNo)}" /></label>
                        <label class="field"><span>Line Amount</span><input type="number" step="0.01" class="input js-fix-amt" value="${Number(ln.lineAmount).toFixed(2)}" /></label>
                        <label class="field"><span>Tax Amount</span><input type="number" step="0.01" class="input js-fix-tax" value="${Number(ln.taxAmount).toFixed(2)}" /></label>
                        <button type="button" class="btn btn-outline btn-sm js-fix-match">Match Header</button>
                    </div>
                `).join("");

                return `
                    <div class="fix-card" data-doc="${escapeHtml(inv.externalDocNo)}">
                        <div class="row-between">
                            <div>
                                <strong class="doc-strong">${escapeHtml(inv.externalDocNo)}</strong>
                                <span class="help-text" style="margin-left:8px;">Customer: ${escapeHtml(inv.customerNo)} &middot; Date: ${escapeHtml(inv.postingDate)}</span>
                            </div>
                            <span class="badge badge-Error">Error</span>
                        </div>
                        <div class="fix-reason">
                            <strong>Problem:</strong> ${escapeHtml(inv.errorMessage || "Validation failed")}
                            <br/><span style="font-size:12px;">Header Total: <strong>${fmtMoney(inv.totalAmount)}</strong> vs Lines + Tax Sum: <strong>${fmtMoney(inv.calculatedLineTotal)}</strong> &middot; Valid G/L Accounts: ${escapeHtml(validAccountsText)}</span>
                        </div>
                        <div class="grid-3 mb-8">
                            <label class="field">
                                <span>Header Total Amount</span>
                                <input type="number" step="0.01" class="input js-fix-hdr-total" value="${Number(inv.totalAmount).toFixed(2)}" />
                            </label>
                        </div>
                        <div class="lines-stack mb-12">${linesHtml}</div>
                        <div class="row-between">
                            <div class="row-gap">
                                <button type="button" class="btn btn-outline btn-sm js-open-edit" data-doc="${escapeHtml(inv.externalDocNo)}">Open Full Editor</button>
                                <button type="button" class="btn btn-danger-outline btn-sm js-delete-one" data-doc="${escapeHtml(inv.externalDocNo)}">Delete</button>
                            </div>
                            <button type="button" class="btn btn-primary js-fix-save-validate">Fix &amp; Re-Validate</button>
                        </div>
                    </div>
                `;
            }).join("");
        }

        // All invoices overview table
        const q = state.searchQuery.trim().toLowerCase();
        const filtered = invoices.filter((inv) => !q
            || inv.externalDocNo.toLowerCase().includes(q)
            || inv.customerNo.toLowerCase().includes(q)
            || (inv.errorMessage || "").toLowerCase().includes(q));

        const tbody = $("step2TableBody");
        if (filtered.length === 0) {
            tbody.innerHTML = `<tr><td colspan="8"><div class="empty-box">No invoices match your search.</div></td></tr>`;
            return;
        }

        tbody.innerHTML = filtered.map((inv) => `
            <tr>
                <td class="doc-strong">${escapeHtml(inv.externalDocNo)}</td>
                <td>${escapeHtml(inv.customerNo)}</td>
                <td>${escapeHtml(inv.postingDate)}</td>
                <td class="num">${fmtMoney(inv.totalAmount)}</td>
                <td class="num">${fmtMoney(inv.calculatedLineTotal)}</td>
                <td><span class="badge badge-${escapeHtml(inv.syncStatus)}">${escapeHtml(inv.syncStatus)}</span></td>
                <td>${escapeHtml(inv.errorMessage || (inv.syncStatus === "Pending" ? "Waiting for validation check" : "Passed"))}</td>
                <td class="num">
                    <button class="btn btn-outline btn-sm js-open-edit" data-doc="${escapeHtml(inv.externalDocNo)}" type="button">Edit</button>
                    <button class="btn btn-danger-outline btn-sm js-delete-one" data-doc="${escapeHtml(inv.externalDocNo)}" type="button">Delete</button>
                </td>
            </tr>
        `).join("");
    }

    async function renderStep3() {
        const ready = (state.dashboard?.invoices || []).filter((i) => i.syncStatus === "Validated");
        const container = $("readyInvoicesList");

        if (ready.length === 0) {
            container.innerHTML = `<div class="empty-box">No validated invoices ready right now. Run Step 2 to validate pending invoices.</div>`;
            $("step3PreviewTitle").textContent = "Business Central JSON Preview";
            $("step3JsonPreview").textContent = "No validated invoice selected.";
            state.selectedReadyDoc = null;
            return;
        }

        if (!state.selectedReadyDoc || !ready.some((r) => r.externalDocNo === state.selectedReadyDoc)) {
            state.selectedReadyDoc = ready[0].externalDocNo;
        }

        container.innerHTML = ready.map((inv) => `
            <div class="ready-card ${inv.externalDocNo === state.selectedReadyDoc ? "selected" : ""}" data-doc="${escapeHtml(inv.externalDocNo)}">
                <div class="row-between">
                    <div>
                        <div class="doc-strong">${escapeHtml(inv.externalDocNo)}</div>
                        <div class="help-text" style="margin:2px 0 0;">${escapeHtml(inv.customerNo)} &middot; ${escapeHtml(inv.postingDate)} &middot; Total: <strong>${fmtMoney(inv.totalAmount)}</strong></div>
                    </div>
                    <button class="btn btn-success btn-sm js-send-one" data-doc="${escapeHtml(inv.externalDocNo)}" type="button">Send Now</button>
                </div>
            </div>
        `).join("");

        try {
            const prev = await apiFetch(`/api/invoices/${encodeURIComponent(state.selectedReadyDoc)}/preview`);
            $("step3PreviewTitle").textContent = `JSON Preview for ${state.selectedReadyDoc}`;
            $("step3JsonPreview").textContent = prev.payloadJson;
        } catch (err) {
            $("step3JsonPreview").textContent = `// ${err.message}`;
        }
    }

    function renderStep4() {
        const logs = state.dashboard?.auditLogs || [];
        const tbody = $("auditTableBody");

        if (logs.length === 0) {
            tbody.innerHTML = `<tr><td colspan="4"><div class="empty-box">No invoices have been sent yet.</div></td></tr>`;
            $("auditViewerTitle").textContent = "Saved JSON Receipt";
            $("auditJsonViewer").textContent = "Send a validated invoice in Step 3 to see its saved audit receipt here.";
            return;
        }

        if (!state.selectedAuditId || !logs.some((l) => l.logID === state.selectedAuditId)) {
            state.selectedAuditId = logs[0].logID;
        }

        tbody.innerHTML = logs.map((l) => `
            <tr class="clickable ${l.logID === state.selectedAuditId ? "selected" : ""}" data-log-id="${l.logID}">
                <td>#${l.logID}</td>
                <td class="doc-strong">${escapeHtml(l.externalDocNo)}</td>
                <td>${escapeHtml(l.loggedAt)}</td>
                <td><span class="badge ${l.httpStatus >= 200 && l.httpStatus < 300 ? "badge-Synced" : "badge-Error"}">HTTP ${l.httpStatus}</span></td>
            </tr>
        `).join("");

        const active = logs.find((l) => l.logID === state.selectedAuditId);
        if (active) {
            $("auditViewerTitle").textContent = `Receipt #${active.logID} — ${active.externalDocNo} (HTTP ${active.httpStatus})`;
            $("auditJsonViewer").textContent = active.payloadJSON;
        }
    }

    function renderAccountsTable() {
        const accounts = state.dashboard?.masterAccounts || [];
        const tbody = $("accountsTableBody");
        if (accounts.length === 0) {
            tbody.innerHTML = `<tr><td colspan="4"><div class="empty-box">No G/L accounts yet. Add one below.</div></td></tr>`;
            return;
        }
        tbody.innerHTML = accounts.map((a) => `
            <tr>
                <td class="doc-strong">${escapeHtml(a.accountNo)}</td>
                <td>${escapeHtml(a.accountName)}</td>
                <td>${escapeHtml(a.accountType)}</td>
                <td class="num"><button type="button" class="btn btn-danger-outline btn-sm js-delete-account" data-acc="${escapeHtml(a.accountNo)}">Delete</button></td>
            </tr>
        `).join("");
    }

    // Blank Step 1 Line Row Builder
    function addBlankNewLineRow() {
        const row = document.createElement("div");
        row.className = "line-row";
        row.innerHTML = `
            <label class="field"><span>Line No</span><input type="number" class="input nl-lineno" placeholder="10000" /></label>
            <label class="field"><span>G/L Account *</span><input type="text" class="input nl-gl" list="glAccountsList" placeholder="e.g. 4010" required /></label>
            <label class="field"><span>Line Amount *</span><input type="number" step="0.01" class="input nl-amt" placeholder="0.00" required /></label>
            <label class="field"><span>Tax Amount *</span><input type="number" step="0.01" class="input nl-tax" placeholder="0.00" required /></label>
            <button type="button" class="btn btn-danger-outline btn-sm js-nl-del">&times;</button>
        `;
        row.querySelector(".js-nl-del").addEventListener("click", () => {
            if ($("newLinesList").children.length > 1) {
                row.remove();
                updateNewLinesSum();
            }
        });
        $("newLinesList").appendChild(row);
    }

    function updateNewLinesSum() {
        let sum = 0;
        document.querySelectorAll("#newLinesList .line-row").forEach((r) => {
            sum += (parseFloat(r.querySelector(".nl-amt").value) || 0)
                 + (parseFloat(r.querySelector(".nl-tax").value) || 0);
        });
        $("newLinesSum").textContent = fmtMoney(sum);
    }

    function resetStep1FormBlank() {
        $("newDocNo").value = "";
        $("newCustNo").value = "";
        $("newPostDate").value = todayIso();
        $("newTotalAmt").value = "";
        $("newLinesList").innerHTML = "";
        addBlankNewLineRow();
        updateNewLinesSum();
    }

    // Edit Modal Helpers
    function addEditLineRow(ln) {
        const row = document.createElement("div");
        row.className = "line-row";
        row.dataset.lineId = ln.lineID || 0;
        row.dataset.lineNo = ln.lineNo || 0;
        row.innerHTML = `
            <label class="field"><span>Line No</span><input type="number" class="input el-lineno" value="${ln.lineNo || ""}" /></label>
            <label class="field"><span>G/L Account *</span><input type="text" class="input el-gl" list="glAccountsList" value="${escapeHtml(ln.glAccountNo || "")}" required /></label>
            <label class="field"><span>Line Amount *</span><input type="number" step="0.01" class="input el-amt" value="${ln.lineAmount !== undefined ? Number(ln.lineAmount).toFixed(2) : ""}" required /></label>
            <label class="field"><span>Tax Amount *</span><input type="number" step="0.01" class="input el-tax" value="${ln.taxAmount !== undefined ? Number(ln.taxAmount).toFixed(2) : ""}" required /></label>
            <button type="button" class="btn btn-danger-outline btn-sm js-el-del">&times;</button>
        `;
        row.querySelector(".js-el-del").addEventListener("click", () => {
            if ($("editLinesContainer").children.length > 1) {
                row.remove();
                updateEditBalance();
            } else {
                showToast("An invoice needs at least 1 line.", "error");
            }
        });
        $("editLinesContainer").appendChild(row);
    }

    function updateEditBalance() {
        const hdr = parseFloat($("editHeaderTotal").value) || 0;
        let sum = 0;
        document.querySelectorAll("#editLinesContainer .line-row").forEach((r) => {
            sum += (parseFloat(r.querySelector(".el-amt").value) || 0)
                 + (parseFloat(r.querySelector(".el-tax").value) || 0);
        });
        $("editLinesSum").textContent = fmtMoney(sum);
        const diff = hdr - sum;
        const tag = $("editBalanceTag");
        if (Math.abs(diff) < 0.005) {
            tag.textContent = "Balanced";
            tag.style.color = "var(--success)";
        } else {
            tag.textContent = `Off by ${fmtMoney(diff)}`;
            tag.style.color = "var(--danger)";
        }
    }

    function openEditModal(docNo) {
        const inv = (state.dashboard?.invoices || []).find((i) => i.externalDocNo === docNo);
        if (!inv) return;
        state.editingDocNo = docNo;
        $("editDocTitle").textContent = docNo;
        $("editCustomerNo").value = inv.customerNo;
        $("editPostingDate").value = inv.postingDate;
        $("editHeaderTotal").value = Number(inv.totalAmount).toFixed(2);

        const errEl = $("editErrorBanner");
        if (inv.errorMessage) {
            errEl.textContent = `Error: ${inv.errorMessage}`;
            errEl.classList.remove("hidden");
        } else {
            errEl.classList.add("hidden");
        }

        $("editLinesContainer").innerHTML = "";
        inv.lines.forEach(addEditLineRow);
        updateEditBalance();
        $("editModal").classList.remove("hidden");
    }

    async function saveEditModal(revalidate) {
        if (!state.editingDocNo) return;
        const step = Number(state.settings?.lineSequenceStep) || 10000;
        const lines = [];
        document.querySelectorAll("#editLinesContainer .line-row").forEach((r, idx) => {
            lines.push({
                lineID: parseInt(r.dataset.lineId, 10) || 0,
                lineNo: parseInt(r.querySelector(".el-lineno").value, 10) || ((idx + 1) * step),
                glAccountNo: r.querySelector(".el-gl").value.trim(),
                lineAmount: parseFloat(r.querySelector(".el-amt").value) || 0,
                taxAmount: parseFloat(r.querySelector(".el-tax").value) || 0
            });
        });

        try {
            const res = await apiFetch(`/api/invoices/${encodeURIComponent(state.editingDocNo)}/repair`, {
                method: "PUT",
                body: JSON.stringify({
                    customerNo: $("editCustomerNo").value.trim(),
                    postingDate: $("editPostingDate").value,
                    totalAmount: parseFloat($("editHeaderTotal").value),
                    revalidateImmediately: revalidate,
                    lines
                })
            });
            showToast(res.message, "success");
            $("editModal").classList.add("hidden");
            await loadDashboard();
        } catch (err) {
            showToast(err.message, "error");
        }
    }

    async function runValidation() {
        const btn = $("btnValidate");
        btn.disabled = true;
        try {
            const res = await apiFetch("/api/validate", { method: "POST" });
            showToast(res.message, "success");
            await loadDashboard();
        } catch (err) {
            showToast(err.message, "error");
        } finally {
            btn.disabled = false;
        }
    }

    async function syncInvoices(docNo = null) {
        const url = docNo ? `/api/sync?docNo=${encodeURIComponent(docNo)}` : "/api/sync";
        try {
            const res = await apiFetch(url, { method: "POST" });
            showToast(res.message, res.syncedCount > 0 ? "success" : "error");
            await loadDashboard();
            if (res.syncedCount > 0) goToStep(4);
        } catch (err) {
            showToast(err.message, "error");
        }
    }

    function wireEvents() {
        // Step Navigation
        document.querySelectorAll(".step-btn").forEach((btn) => {
            btn.addEventListener("click", () => goToStep(btn.dataset.step));
        });
        $("btnGoStep2From1").addEventListener("click", () => goToStep(2));

        // Dynamic CSV Mapper Helpers
        const parseCsvPreviewRows = (rawText) => {
            const text = (rawText || "").replace(/^\uFEFF/, "").trim();
            if (!text) return [];
            const firstLine = text.split(/\r?\n/)[0] || "";
            const commaC = (firstLine.match(/,/g) || []).length;
            const semiC = (firstLine.match(/;/g) || []).length;
            const tabC = (firstLine.match(/\t/g) || []).length;
            const delim = tabC > commaC && tabC >= semiC ? "\t" : (semiC > commaC ? ";" : ",");

            const rows = [];
            let cur = [];
            let val = "";
            let inQuotes = false;
            for (let i = 0; i < text.length; i++) {
                const ch = text[i];
                if (inQuotes) {
                    if (ch === '"' && text[i + 1] === '"') {
                        val += '"';
                        i++;
                    } else if (ch === '"') {
                        inQuotes = false;
                    } else {
                        val += ch;
                    }
                } else if (ch === '"') {
                    inQuotes = true;
                } else if (ch === delim) {
                    cur.push(val.trim());
                    val = "";
                } else if (ch === "\r" || ch === "\n") {
                    if (ch === "\r" && text[i + 1] === "\n") i++;
                    cur.push(val.trim());
                    if (cur.some((c) => c !== "")) rows.push(cur);
                    cur = [];
                    val = "";
                    if (rows.length >= 3) break;
                } else {
                    val += ch;
                }
            }
            if (rows.length < 3 && (val !== "" || cur.length > 0)) {
                cur.push(val.trim());
                if (cur.some((c) => c !== "")) rows.push(cur);
            }
            return rows;
        };

        const guessCsvColumnIndex = (headersNorm, colCount, key, hasHeader) => {
            if (hasHeader) {
                const aliases = {
                    doc: ["externaldocno", "docno", "invoiceno", "documentno", "externaldocumentnumber", "invoice", "doc", "invno"],
                    cust: ["customerno", "customer", "customernumber", "custno", "cust", "client"],
                    date: ["postingdate", "date", "invoicedate", "postdate"],
                    total: ["totalamount", "headertotal", "total", "totalamountincludingtax", "invoicetotal", "grandtotal"],
                    lineno: ["lineno", "sequence", "seq", "linenumber", "line"],
                    gl: ["glaccountno", "glaccount", "gl", "accountno", "accountnumber", "account", "glcode"],
                    lineamt: ["lineamount", "amountexcludingtax", "netamount", "subtotal", "amount", "price"],
                    tax: ["taxamount", "totaltaxamount", "tax", "vat", "vatamount"]
                };
                const list = aliases[key] || [];
                const found = headersNorm.findIndex((h) => list.includes(h));
                if (found >= 0) return found;
            }
            const positional = {
                8: { doc: 0, cust: 1, date: 2, total: 3, lineno: 4, gl: 5, lineamt: 6, tax: 7 },
                7: { doc: 0, cust: 1, date: 2, total: 3, gl: 4, lineamt: 5, tax: 6 },
                6: { doc: 0, cust: 1, total: 2, gl: 3, lineamt: 4, tax: 5 },
                5: { doc: 0, cust: 1, gl: 2, lineamt: 3, tax: 4 },
                4: { doc: 0, cust: 1, gl: 2, lineamt: 3 }
            };
            const map = positional[Math.min(8, colCount)];
            return map && map[key] !== undefined ? map[key] : -1;
        };

        const refreshCsvMapper = () => {
            const box = $("csvMapperBox");
            const grid = $("csvMapperGrid");
            const fmt = $("importFormat").value;
            const raw = $("importTextArea").value;
            $("btnClearCsvFile").classList.toggle("hidden", !raw.trim() && !$("importFileInput").value);

            if (fmt !== "csv" || !raw.trim()) {
                box.classList.add("hidden");
                grid.innerHTML = "";
                return;
            }

            const rows = parseCsvPreviewRows(raw);
            if (rows.length === 0 || rows[0].length === 0) {
                box.classList.add("hidden");
                grid.innerHTML = "";
                return;
            }

            const row0 = rows[0];
            const row1 = rows[1] || [];
            const colCount = Math.max(row0.length, row1.length);
            const norm0 = row0.map((c) => c.toLowerCase().replace(/[^a-z0-9]/g, ""));
            const autoHeader = norm0.some((h) => [
                "externaldocno", "docno", "invoiceno", "documentno", "customerno", "customer",
                "glaccountno", "glaccount", "gl", "lineamount", "amount", "totalamount", "taxamount", "postingdate"
            ].includes(h));
            $("chkCsvHasHeader").checked = autoHeader;

            const fields = [
                { key: "doc", label: "Invoice / Doc No *" },
                { key: "cust", label: "Customer No *" },
                { key: "gl", label: "G/L Account *" },
                { key: "lineamt", label: "Line Amount *" },
                { key: "tax", label: "Tax Amount" },
                { key: "total", label: "Header Total" },
                { key: "date", label: "Posting Date" },
                { key: "lineno", label: "Line No" }
            ];

            const optionsHtml = (selectedIdx) => {
                let opts = `<option value="-1">-- Not in CSV --</option>`;
                for (let i = 0; i < colCount; i++) {
                    const colLabel = autoHeader
                        ? `Col ${i + 1}: ${row0[i] || "(blank)"}${row1[i] ? ` (${row1[i]})` : ""}`
                        : `Col ${i + 1}: ${row0[i] || "(blank)"}`;
                    opts += `<option value="${i}" ${i === selectedIdx ? "selected" : ""}>${escapeHtml(colLabel)}</option>`;
                }
                return opts;
            };

            grid.innerHTML = fields.map((f) => {
                const guessed = guessCsvColumnIndex(norm0, colCount, f.key, autoHeader);
                return `
                    <label class="field">
                        <span>${escapeHtml(f.label)}</span>
                        <select class="input js-csv-col-map" data-field-key="${escapeHtml(f.key)}">${optionsHtml(guessed)}</select>
                    </label>
                `;
            }).join("");

            box.classList.remove("hidden");
        };

        const clearCsvSelection = () => {
            $("importTextArea").value = "";
            $("importFileInput").value = "";
            $("importFileHint").textContent = "";
            $("importFeedback").classList.add("hidden");
            refreshCsvMapper();
        };

        // Step 1: Bulk Import toggle & upload
        $("btnToggleBulk").addEventListener("click", () => {
            $("bulkImportCard").classList.toggle("hidden");
            $("importFeedback").classList.add("hidden");
        });
        $("btnCloseBulk").addEventListener("click", () => $("bulkImportCard").classList.add("hidden"));
        $("btnClearCsvFile").addEventListener("click", clearCsvSelection);

        $("btnDownloadCsvTemplate").addEventListener("click", () => {
            const csvHeader = "ExternalDocNo,CustomerNo,PostingDate,TotalAmount,LineNo,GLAccountNo,LineAmount,TaxAmount\n";
            const blob = new Blob([csvHeader], { type: "text/csv;charset=utf-8;" });
            const url = URL.createObjectURL(blob);
            const a = document.createElement("a");
            a.href = url;
            a.download = "invoices-template.csv";
            document.body.appendChild(a);
            a.click();
            a.remove();
            URL.revokeObjectURL(url);
        });

        $("importFileInput").addEventListener("change", async (e) => {
            const f = e.target.files?.[0];
            if (!f) return;
            const rawText = await f.text();
            $("importTextArea").value = rawText;
            $("importFeedback").classList.add("hidden");
            if (f.name.toLowerCase().endsWith(".json") || rawText.trim().startsWith("[") || rawText.trim().startsWith("{")) {
                $("importFormat").value = "json";
            } else {
                $("importFormat").value = "csv";
            }
            $("importFileHint").textContent = `Loaded "${f.name}" — review mapped columns below and click "Upload & Save Invoices".`;
            refreshCsvMapper();
        });

        $("importFormat").addEventListener("change", refreshCsvMapper);
        $("importTextArea").addEventListener("input", refreshCsvMapper);

        $("importForm").addEventListener("submit", async (e) => {
            e.preventDefault();
            $("importFeedback").classList.add("hidden");
            try {
                const validateNow = $("chkValidateAfterImport").checked;
                const fmt = $("importFormat").value;
                const payload = {
                    format: fmt,
                    content: $("importTextArea").value,
                    validateImmediately: validateNow
                };

                if (fmt === "csv" && !$("csvMapperBox").classList.contains("hidden")) {
                    const colMap = {};
                    document.querySelectorAll("#csvMapperGrid .js-csv-col-map").forEach((sel) => {
                        const idx = parseInt(sel.value, 10);
                        if (!Number.isNaN(idx) && idx >= 0) {
                            colMap[sel.dataset.fieldKey] = idx;
                        }
                    });
                    payload.columnMap = colMap;
                    payload.hasHeaderRow = $("chkCsvHasHeader").checked;
                }

                const res = await apiFetch("/api/import", {
                    method: "POST",
                    body: JSON.stringify(payload)
                });
                showToast(res.message, "success");
                clearCsvSelection();
                $("bulkImportCard").classList.add("hidden");
                await loadDashboard();
                if (validateNow) goToStep(2);
            } catch (err) {
                $("importFeedback").textContent = err.message;
                $("importFeedback").classList.remove("hidden");
                showToast(err.message, "error");
            }
        });

        $("btnDeleteAllInvoices").addEventListener("click", async () => {
            if (!window.confirm("Delete ALL staging invoices from the database?")) return;
            try {
                const res = await apiFetch("/api/invoices", { method: "DELETE" });
                showToast(res.message, "success");
                await loadDashboard();
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        // Step 1: New Invoice Form
        $("newLinesList").addEventListener("input", updateNewLinesSum);
        $("btnAddNewLine").addEventListener("click", addBlankNewLineRow);
        $("btnNewMatchTotal").addEventListener("click", () => {
            let sum = 0;
            document.querySelectorAll("#newLinesList .line-row").forEach((r) => {
                sum += (parseFloat(r.querySelector(".nl-amt").value) || 0)
                     + (parseFloat(r.querySelector(".nl-tax").value) || 0);
            });
            $("newTotalAmt").value = sum.toFixed(2);
        });
        $("ingestForm").addEventListener("submit", async (e) => {
            e.preventDefault();
            const step = Number(state.settings?.lineSequenceStep) || 10000;
            const lines = [];
            document.querySelectorAll("#newLinesList .line-row").forEach((r, idx) => {
                lines.push({
                    lineNo: parseInt(r.querySelector(".nl-lineno").value, 10) || ((idx + 1) * step),
                    glAccountNo: r.querySelector(".nl-gl").value.trim(),
                    lineAmount: parseFloat(r.querySelector(".nl-amt").value) || 0,
                    taxAmount: parseFloat(r.querySelector(".nl-tax").value) || 0
                });
            });
            try {
                const res = await apiFetch("/api/invoices", {
                    method: "POST",
                    body: JSON.stringify({
                        externalDocNo: $("newDocNo").value.trim(),
                        customerNo: $("newCustNo").value.trim(),
                        postingDate: $("newPostDate").value,
                        totalAmount: parseFloat($("newTotalAmt").value) || 0,
                        lines
                    })
                });
                showToast(res.message, "success");
                resetStep1FormBlank();
                await loadDashboard();
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        // Step 2: Validate, Search, Inline Fix Cards
        $("btnValidate").addEventListener("click", runValidation);
        $("searchInput").addEventListener("input", (e) => {
            state.searchQuery = e.target.value;
            renderStep2();
        });

        $("errorCardsList").addEventListener("click", async (e) => {
            const card = e.target.closest(".fix-card");
            if (!card) return;
            const docNo = card.dataset.doc;

            if (e.target.closest(".js-fix-match")) {
                let sum = 0;
                card.querySelectorAll(".line-row").forEach((r) => {
                    sum += (parseFloat(r.querySelector(".js-fix-amt").value) || 0)
                         + (parseFloat(r.querySelector(".js-fix-tax").value) || 0);
                });
                card.querySelector(".js-fix-hdr-total").value = sum.toFixed(2);
                return;
            }

            if (e.target.closest(".js-fix-save-validate")) {
                const lines = [];
                card.querySelectorAll(".line-row").forEach((r) => {
                    lines.push({
                        lineID: parseInt(r.dataset.lineId, 10),
                        lineNo: parseInt(r.dataset.lineNo, 10),
                        glAccountNo: r.querySelector(".js-fix-gl").value.trim(),
                        lineAmount: parseFloat(r.querySelector(".js-fix-amt").value) || 0,
                        taxAmount: parseFloat(r.querySelector(".js-fix-tax").value) || 0
                    });
                });
                try {
                    const res = await apiFetch(`/api/invoices/${encodeURIComponent(docNo)}/repair`, {
                        method: "PUT",
                        body: JSON.stringify({
                            totalAmount: parseFloat(card.querySelector(".js-fix-hdr-total").value),
                            revalidateImmediately: true,
                            lines
                        })
                    });
                    showToast(res.message, "success");
                    await loadDashboard();
                } catch (err) {
                    showToast(err.message, "error");
                }
            }
        });

        // Global Edit & Delete triggers
        document.body.addEventListener("click", async (e) => {
            const editBtn = e.target.closest(".js-open-edit");
            if (editBtn) {
                openEditModal(editBtn.dataset.doc);
                return;
            }
            const delBtn = e.target.closest(".js-delete-one");
            if (delBtn) {
                const doc = delBtn.dataset.doc;
                if (!window.confirm(`Delete invoice ${doc}?`)) return;
                try {
                    const res = await apiFetch(`/api/invoices/${encodeURIComponent(doc)}`, { method: "DELETE" });
                    showToast(res.message, "success");
                    await loadDashboard();
                } catch (err) {
                    showToast(err.message, "error");
                }
            }
        });
        $("btnCloseEdit").addEventListener("click", () => $("editModal").classList.add("hidden"));
        $("editHeaderTotal").addEventListener("input", updateEditBalance);
        $("editLinesContainer").addEventListener("input", updateEditBalance);
        $("btnEditMatchTotal").addEventListener("click", () => {
            let sum = 0;
            document.querySelectorAll("#editLinesContainer .line-row").forEach((r) => {
                sum += (parseFloat(r.querySelector(".el-amt").value) || 0)
                     + (parseFloat(r.querySelector(".el-tax").value) || 0);
            });
            $("editHeaderTotal").value = sum.toFixed(2);
            updateEditBalance();
        });
        $("btnEditAddLine").addEventListener("click", () => {
            const step = Number(state.settings?.lineSequenceStep) || 10000;
            const nextSeq = ($("editLinesContainer").children.length + 1) * step;
            addEditLineRow({ lineID: 0, lineNo: nextSeq, glAccountNo: "", lineAmount: 0, taxAmount: 0 });
            updateEditBalance();
        });
        $("btnEditSavePending").addEventListener("click", () => saveEditModal(false));
        $("btnEditSaveValidate").addEventListener("click", () => saveEditModal(true));
        $("btnEditDelete").addEventListener("click", async () => {
            if (!state.editingDocNo) return;
            if (!window.confirm(`Delete invoice ${state.editingDocNo}?`)) return;
            try {
                const res = await apiFetch(`/api/invoices/${encodeURIComponent(state.editingDocNo)}`, { method: "DELETE" });
                showToast(res.message, "success");
                $("editModal").classList.add("hidden");
                await loadDashboard();
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        // Step 3: Ready list & Send
        $("btnSyncAll").addEventListener("click", () => syncInvoices(null));
        $("readyInvoicesList").addEventListener("click", (e) => {
            const sendBtn = e.target.closest(".js-send-one");
            if (sendBtn) {
                e.stopPropagation();
                syncInvoices(sendBtn.dataset.doc);
                return;
            }
            const card = e.target.closest(".ready-card");
            if (!card) return;
            state.selectedReadyDoc = card.dataset.doc;
            renderStep3();
        });
        $("btnCopyStep3Json").addEventListener("click", async () => {
            await navigator.clipboard.writeText($("step3JsonPreview").textContent);
            showToast("Copied JSON preview.", "success");
        });

        // Step 4: Audit table click & copy
        $("auditTableBody").addEventListener("click", (e) => {
            const tr = e.target.closest("tr[data-log-id]");
            if (!tr) return;
            state.selectedAuditId = parseInt(tr.dataset.logId, 10);
            renderStep4();
        });
        $("btnCopyAuditJson").addEventListener("click", async () => {
            await navigator.clipboard.writeText($("auditJsonViewer").textContent);
            showToast("Copied audit JSON.", "success");
        });

        // Accounts Modal
        $("btnOpenAccounts").addEventListener("click", () => $("accountsModal").classList.remove("hidden"));
        $("btnCloseAccounts").addEventListener("click", () => $("accountsModal").classList.add("hidden"));
        $("accountsTableBody").addEventListener("click", async (e) => {
            const btn = e.target.closest(".js-delete-account");
            if (!btn) return;
            const accNo = btn.dataset.acc;
            if (!window.confirm(`Delete G/L Account ${accNo}?`)) return;
            try {
                const res = await apiFetch(`/api/accounts/${encodeURIComponent(accNo)}`, { method: "DELETE" });
                showToast(res.message, "success");
                await loadDashboard();
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        $("addAccountForm").addEventListener("submit", async (e) => {
            e.preventDefault();
            try {
                const res = await apiFetch("/api/accounts", {
                    method: "POST",
                    body: JSON.stringify({
                        accountNo: $("newAccNo").value.trim(),
                        accountName: $("newAccName").value.trim(),
                        accountType: $("newAccType").value.trim()
                    })
                });
                showToast(res.message, "success");
                $("newAccNo").value = "";
                $("newAccName").value = "";
                $("newAccType").value = "";
                await loadDashboard();
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        // Settings Modal
        $("btnOpenSettings").addEventListener("click", () => $("settingsModal").classList.remove("hidden"));
        $("btnCloseSettings").addEventListener("click", () => $("settingsModal").classList.add("hidden"));
        $("btnCloseSettingsFooter").addEventListener("click", () => $("settingsModal").classList.add("hidden"));
        $("cfgIntegratedSec").addEventListener("change", toggleSettingsRows);
        $("cfgBcMode").addEventListener("change", toggleSettingsRows);

        const gatherSettings = () => {
            const payloadFieldMap = {};
            document.querySelectorAll("#fieldMapContainer .js-fmap").forEach((inp) => {
                payloadFieldMap[inp.dataset.sourceKey] = inp.value.trim();
            });
            return {
                sqlServer: $("cfgSqlServer").value.trim(),
                database: $("cfgDatabase").value.trim(),
                useIntegratedSecurity: $("cfgIntegratedSec").checked,
                sqlUsername: $("cfgSqlUser").value.trim(),
                sqlPassword: $("cfgSqlPass").value,
                validationProcName: $("cfgValProc").value.trim(),
                bcTargetMode: $("cfgBcMode").value,
                defaultLineType: $("cfgLineType").value.trim(),
                mockBcStatusCode: parseInt($("cfgMockStatus").value, 10) || 201,
                pollIntervalMs: parseInt($("cfgPollMs").value, 10) || 3000,
                bcTargetUrl: $("cfgBcUrl").value.trim(),
                bcBearerToken: $("cfgBcToken").value,
                defaultCurrencyCode: $("cfgCurrency").value.trim().toUpperCase(),
                lineSequenceStep: parseInt($("cfgSeqStep").value, 10) || 10000,
                includeDocumentDate: $("cfgIncludeDocDate").checked,
                payloadFieldMap
            };
        };

        $("btnDiscoverDbs").addEventListener("click", async () => {
            try {
                const res = await apiFetch("/api/settings/databases", {
                    method: "POST",
                    body: JSON.stringify(gatherSettings())
                });
                $("sqlDatabasesList").innerHTML = (res.databases || []).map((d) => `<option value="${escapeHtml(d)}"></option>`).join("");
                showToast(`Found ${(res.databases || []).length} database(s).`, "success");
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        $("btnTestConn").addEventListener("click", async () => {
            try {
                const res = await apiFetch("/api/settings/test", {
                    method: "POST",
                    body: JSON.stringify(gatherSettings())
                });
                showToast(res.message, "success");
            } catch (err) {
                showToast(err.message, "error");
            }
        });

        $("settingsForm").addEventListener("submit", async (e) => {
            e.preventDefault();
            try {
                const res = await apiFetch("/api/settings", {
                    method: "PUT",
                    body: JSON.stringify(gatherSettings())
                });
                showToast(res.message, "success");
                $("settingsModal").classList.add("hidden");
                await loadSettings();
                await checkHealth();
                await loadDashboard();
            } catch (err) {
                showToast(err.message, "error");
            }
        });
    }

    async function init() {
        wireEvents();
        resetStep1FormBlank();
        goToStep(1);
        await checkHealth();
        try {
            await loadSettings();
            await loadDashboard();
        } catch (err) {
            showToast(`Could not load data: ${err.message}`, "error");
        }
    }

    init();
})();
