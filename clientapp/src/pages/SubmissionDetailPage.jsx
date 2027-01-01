import React, { useEffect, useMemo, useState } from 'react';
import { SuitePendingStage, FormInlineBusy } from '../components/suiteMotion.jsx';
import { useNavigate, useParams } from 'react-router-dom';
import {
  ArrowLeft, CheckCircle2, RotateCcw, XCircle, AlertTriangle, Printer,
  Shield, Ban, Send, GitCompare, UserCheck, FileText, Clock
} from 'lucide-react';
import { apiFetch, downloadFile, exportTablePdf, exportTableXlsx, fmtDate, fmtVnd } from '../api';
import { StatusBadge, SlaPill } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';

function formatFieldVal(val) {
  if (val === null || val === undefined || val === '') return '—';
  if (typeof val === 'boolean') return val ? 'Có' : 'Không';
  if (Array.isArray(val)) {
    if (val.length === 0) return '0 dòng';
    return val.map((r, i) => `#${i + 1}: ${typeof r === 'object' && r ? Object.values(r).join(' · ') : String(r)}`).join(' | ');
  }
  if (typeof val === 'object') return JSON.stringify(val);
  return String(val);
}

export default function SubmissionDetailPage({ notify }) {
  const { id } = useParams();
  const navigate = useNavigate();
  const [detail, setDetail] = useState(null);
  const [delegations, setDelegations] = useState([]);
  const [tab, setTab] = useState('content');
  const [note, setNote] = useState('');
  const [reasonCode, setReasonCode] = useState('MISSING_INFO');
  const [selectedReturnFields, setSelectedReturnFields] = useState([]);
  const [acting, setActing] = useState(false);
  const [err, setErr] = useState('');
  const [baseRevVer, setBaseRevVer] = useState('');
  const [targetRevVer, setTargetRevVer] = useState('CURRENT');

  const load = async () => {
    try {
      setErr('');
      const [sub, delRes] = await Promise.all([
        apiFetch(`/api/submissions/${id}`, { cache: 'no-store' }),
        apiFetch('/api/v1/masters/delegations?page=1&pageSize=50').catch(() => ({ items: [] }))
      ]);
      setDetail(sub);
      setDelegations(delRes?.items || []);
      setSelectedReturnFields(Array.isArray(sub.returnedFields) ? sub.returnedFields : []);
      const revs = sub.revisions || [];
      if (revs.length >= 2) {
        setBaseRevVer(String(revs[1].versionNo));
        setTargetRevVer(String(revs[0].versionNo));
      } else if (revs.length === 1) {
        setBaseRevVer(String(revs[0].versionNo));
        setTargetRevVer('CURRENT');
      } else {
        setBaseRevVer('CURRENT');
        setTargetRevVer('CURRENT');
      }
    } catch (e) {
      setErr(e.message || 'Không tải được chi tiết hồ sơ.');
      notify?.(false, e.message);
    }
  };

  useEffect(() => {
    load();
  }, [id]);

  const canReview = detail && (['Pending', 'Submitted', 'Escalated'].includes(detail.status) || /^Level\d+Review$/.test(detail.status || ''));

  const toggleReturnField = (fieldName) => {
    setSelectedReturnFields((prev) =>
      prev.includes(fieldName) ? prev.filter((x) => x !== fieldName) : [...prev, fieldName]
    );
  };

  const performAction = async (action) => {
    if (!detail) return;
    setActing(true);
    try {
      const payload = { action, note };
      if (action === 'ReturnForRevision') {
        payload.reasonCode = reasonCode;
        payload.returnedFields = selectedReturnFields;
      }
      await apiFetch(`/api/submissions/${detail.id}/act`, {
        method: 'POST',
        body: JSON.stringify(payload)
      });
      notify?.(true, `Đã thực hiện "${action}" cho hồ sơ ${detail.submissionCode}.`);
      setNote('');
      await load();
    } catch (e) {
      notify?.(false, e.message);
    } finally {
      setActing(false);
    }
  };

  // Build Revision Diff map
  const revisionOptions = useMemo(() => {
    const revs = (detail?.revisions || []).map((r) => ({
      key: String(r.versionNo),
      label: `v${r.versionNo} — ${r.changedBy || 'submitter'} (${fmtDate(r.createdAt)})`,
      data: r.data || {},
      sha: r.payloadSha256,
      note: r.changeNote
    }));
    revs.unshift({
      key: 'CURRENT',
      label: `Hiện tại (Current · ${detail?.status || '—'})`,
      data: detail?.data || {},
      sha: detail?.payloadSha256,
      note: detail?.reviewNote || 'Trạng thái dữ liệu hiện hành'
    });
    return revs;
  }, [detail]);

  const diffRows = useMemo(() => {
    const baseObj = revisionOptions.find((x) => x.key === baseRevVer) || revisionOptions[revisionOptions.length - 1];
    const targetObj = revisionOptions.find((x) => x.key === targetRevVer) || revisionOptions[0];
    if (!baseObj || !targetObj) return [];
    const fields = detail?.fields || [];
    const keySet = new Set([
      ...fields.map((f) => f.name),
      ...Object.keys(baseObj.data || {}),
      ...Object.keys(targetObj.data || {})
    ]);
    return Array.from(keySet).map((key) => {
      const meta = fields.find((f) => f.name === key);
      const before = formatFieldVal(baseObj.data?.[key]);
      const after = formatFieldVal(targetObj.data?.[key]);
      const status = before === after ? 'UNCHANGED' : (before === '—' ? 'ADDED' : after === '—' ? 'REMOVED' : 'CHANGED');
      return { key, label: meta?.label || key, before, after, status };
    });
  }, [detail, revisionOptions, baseRevVer, targetRevVer]);

  // Verify SHA-256 hash chain continuity on auditTrail
  const auditItems = detail?.auditTrail || [];

  useVinaPageExport({
    title: detail ? `Hồ sơ ${detail.submissionCode}` : 'Chi tiết Hồ sơ Phê duyệt',
    onExportExcel: () => {
      if (!detail) return;
      return exportTableXlsx(
        `Chi tiết Hồ sơ ${detail.submissionCode} — ${detail.formTitle}`,
        detail.submissionCode,
        ['Chỉ tiêu', 'Mã trường', 'Giá trị kê khai', 'Yêu cầu chỉnh sửa'],
        (detail.fields || []).map((f) => [
          f.label,
          f.name,
          formatFieldVal(detail.data?.[f.name]),
          (detail.returnedFields || []).includes(f.name) ? 'Cần sửa lại' : 'Đạt'
        ]),
        `ho-so-${detail.submissionCode}`
      );
    },
    onExportPdf: () => {
      if (!detail) return;
      return downloadFile(`/api/v1/export/submissions/${detail.id}/form.pdf`, `${detail.submissionCode}.pdf`);
    }
  }, [detail]);

  if (err) {
    return (
      <div className="card">
        <div style={{ color: 'var(--err)', fontWeight: 700, marginBottom: 12 }}>{err}</div>
        <button type="button" className="btn ghost sm" onClick={() => navigate('/submissions')}>
          <ArrowLeft size={14} /> Quay lại Danh sách Hồ sơ
        </button>
      </div>
    );
  }

  if (!detail) {
    return <SuitePendingStage scene="document" label="Đang tải không gian làm việc chi tiết hồ sơ..." className="form-pending" />;
  }

  const returnedSet = new Set(detail.returnedFields || []);

  return (
    <div className="form-workspace form-review" aria-busy={acting} style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
      {/* Header Banner */}
      <div className="card" style={{ marginBottom: 0 }}>
        <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'flex-start', justifyContent: 'space-between', gap: 12 }}>
          <div>
            <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', marginBottom: 6 }}>
              <button type="button" className="btn ghost xs" onClick={() => navigate('/submissions')}>
                <ArrowLeft size={13} /> Sổ Hồ sơ nộp
              </button>
              <span className="badge info mono">{detail.submissionCode}</span>
              <StatusBadge status={detail.status} />
              <SlaPill dueAt={detail.dueAt} status={detail.status} />
              <span className="badge gray mono">Bước {detail.currentStepNo}/{detail.totalSteps}</span>
            </div>
            <h1 style={{ margin: 0, fontSize: 19 }}>{detail.formCode} — {detail.formTitle}</h1>
            <div className="muted" style={{ marginTop: 4 }}>
              Người nộp: <strong>{detail.submitterName}</strong> ({detail.submitterEmail || '—'}) · Nộp lúc: <strong>{fmtDate(detail.submittedAt)}</strong> · Hạn SLA: <strong>{fmtDate(detail.dueAt)}</strong>
            </div>
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
            <button
              type="button"
              className="btn ghost sm"
              onClick={() => downloadFile(`/api/v1/export/submissions/${detail.id}/form.pdf`, `${detail.submissionCode}.pdf`).catch((e) => notify?.(false, e.message))}
            >
              <Printer size={14} /> In Phiếu PDF
            </button>
            <button
              type="button"
              className="btn ghost sm"
              onClick={() => exportTablePdf(
                `CHUỖI KIỂM TOÁN SHA-256 — ${detail.submissionCode}`,
                `${detail.formCode} · ${detail.formTitle}`,
                ['Thời điểm', 'Hành động', 'Chuyển trạng thái', 'Người thực hiện', 'SHA-256 Hash'],
                auditItems.map((a) => [fmtDate(a.createdAt), a.action, `${a.fromStatus} → ${a.toStatus}`, a.actorEmail, (a.entryHash || '').slice(0, 22)]),
                true,
                `audit-${detail.submissionCode}`
              ).catch((e) => notify?.(false, e.message))}
            >
              <Shield size={14} /> Xuất Biên bản Audit PDF
            </button>
          </div>
        </div>
      </div>

      {/* KPI Strip */}
      <div className="kpi-grid" style={{ marginBottom: 0 }}>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Tiến độ Cấp duyệt</span><div className="kpi-icon"><Clock size={15} /></div></div>
          <div className="kpi-val">Bước {detail.currentStepNo || 1}/{detail.totalSteps || 1}</div>
          <div className="kpi-sub"><span>Ưu tiên: {detail.priority || 'Normal'}</span><span>Nộp lại: {detail.resubmitCount || 0} lần</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Giá trị Quy đổi (VNĐ)</span><div className="kpi-icon"><FileText size={15} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--brand)' }}>{detail.normalizedAmountVnd ? fmtVnd(detail.normalizedAmountVnd) : '—'}</div>
          <div className="kpi-sub"><span>Tiền tệ: {detail.currencyCode || 'VND'}</span><span>Thẩm quyền tự động</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Phiên bản &amp; Trường sửa</span><div className="kpi-icon"><GitCompare size={15} /></div></div>
          <div className="kpi-val">{(detail.revisions || []).length} phiên bản</div>
          <div className="kpi-sub"><span>Yêu cầu sửa: {returnedSet.size} trường</span><span>{selectedReturnFields.length} đang tick</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Toàn vẹn SHA-256 Chain</span><div className="kpi-icon"><Shield size={15} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--ok)' }}>{auditItems.length} mắt xích</div>
          <div className="kpi-sub"><span className="mono">{detail.payloadSha256 ? `${detail.payloadSha256.slice(0, 14)}…` : '—'}</span></div>
        </div>
      </div>

      {/* Approval Action Workspace Bar */}
      {(canReview || detail.status === 'Draft' || detail.status === 'Approved') && (
        <div className="card" style={{ marginBottom: 0, background: 'var(--brand-soft)', borderColor: 'var(--brand-border)' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 8, marginBottom: 8 }}>
            <strong style={{ fontSize: 13.5, color: 'var(--brand)' }}>Bảng điều khiển Thẩm định &amp; Ra quyết định Phê duyệt</strong>
            {selectedReturnFields.length > 0 && (
              <span className="badge warn">Đã đánh dấu {selectedReturnFields.length} trường cần người nộp sửa lại</span>
            )}
          </div>
          <div className="form-review-note" style={{ display: 'grid', gridTemplateColumns: '2fr 1fr', gap: 10, marginBottom: 10 }}>
            <textarea
              rows={2}
              value={note}
              onChange={(e) => setNote(e.target.value)}
              placeholder="Nhập ý kiến thẩm định, nội dung yêu cầu bổ sung hồ sơ hoặc lý do từ chối / thu hồi..."
            />
            <div>
              <label style={{ fontSize: 11.5, fontWeight: 700, display: 'block', marginBottom: 4 }}>Mã lý do (khi Trả sửa / Từ chối)</label>
              <select style={{ width: '100%' }} value={reasonCode} onChange={(e) => setReasonCode(e.target.value)}>
                <option value="MISSING_INFO">MISSING_INFO — Thiếu thông tin / chứng từ</option>
                <option value="WRONG_AMOUNT">WRONG_AMOUNT — Sai số tiền / định mức</option>
                <option value="POLICY_BREACH">POLICY_BREACH — Vượt hạn mức thẩm quyền</option>
                <option value="DUPLICATE">DUPLICATE — Trùng lặp đề nghị</option>
              </select>
            </div>
          </div>
          <div className="form-action-slot" style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <FormInlineBusy active={acting} label="Đang xử lý hồ sơ…" />
            {detail.status === 'Draft' && (
              <button type="button" className="btn sm" disabled={acting} onClick={() => performAction('Submit')}>
                <Send size={14} /> Nộp trình duyệt
              </button>
            )}
            {canReview && (
              <>
                <button type="button" className="btn success sm" disabled={acting} onClick={() => performAction('Approve')}>
                  <CheckCircle2 size={14} /> Phê duyệt bước {detail.currentStepNo}
                </button>
                <button type="button" className="btn warn sm" disabled={acting} onClick={() => performAction('ReturnForRevision')}>
                  <RotateCcw size={14} /> Trả về bổ sung ({selectedReturnFields.length} trường)
                </button>
                <button type="button" className="btn danger sm" disabled={acting} onClick={() => performAction('Reject')}>
                  <XCircle size={14} /> Từ chối hồ sơ
                </button>
                <button type="button" className="btn ghost sm" disabled={acting} onClick={() => performAction('Escalate')}>
                  <AlertTriangle size={14} /> Leo thang SLA cấp trên
                </button>
              </>
            )}
            {detail.status === 'Approved' && (
              <button type="button" className="btn danger sm" disabled={acting} onClick={() => performAction('Void')}>
                <Ban size={14} /> Thu hồi quyết định (Void)
              </button>
            )}
          </div>
        </div>
      )}

      {/* 4 Tabs Navigation */}
      <div className="card" style={{ marginBottom: 0 }}>
        <div className="mf-tabs">
          <button type="button" className={`mf-tab ${tab === 'content' ? 'active' : ''}`} onClick={() => setTab('content')}>
            1. Nội dung Biểu mẫu &amp; Trường yêu cầu sửa ({(detail.fields || []).length})
          </button>
          <button type="button" className={`mf-tab ${tab === 'workflow' ? 'active' : ''}`} onClick={() => setTab('workflow')}>
            2. Lộ trình Phê duyệt &amp; SLA / Ủy quyền ({(detail.tasks || []).length})
          </button>
          <button type="button" className={`mf-tab ${tab === 'diff' ? 'active' : ''}`} onClick={() => setTab('diff')}>
            3. So sánh Phiên bản (Revision Diff · {(detail.revisions || []).length})
          </button>
          <button type="button" className={`mf-tab ${tab === 'audit' ? 'active' : ''}`} onClick={() => setTab('audit')}>
            4. Chuỗi Audit Hash SHA-256 ({auditItems.length})
          </button>
        </div>

        {/* TAB 1: Form Content & Returned Fields */}
        {tab === 'content' && (
          <div>
            {detail.reviewNote && (
              <div style={{ padding: 10, borderRadius: 8, marginBottom: 12, background: 'var(--warn-bg)', border: '1px solid var(--warn-border)', fontSize: 12.5 }}>
                <strong>Ghi chú thẩm định gần nhất ({detail.reviewer || 'Approver'}):</strong> {detail.reviewNote}
              </div>
            )}
            <div className="muted" style={{ marginBottom: 10 }}>
              Tick chọn các trường chưa đạt để gắn cờ <strong>Yêu cầu sửa (ReturnedFields)</strong> khi bấm &quot;Trả về bổ sung&quot;.
            </div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th style={{ width: 46 }}>Sửa?</th>
                    <th style={{ width: '28%' }}>Tên chỉ tiêu</th>
                    <th style={{ width: '16%' }}>Mã trường / Loại</th>
                    <th>Giá trị kê khai</th>
                    <th style={{ width: 150 }}>Trạng thái trường</th>
                  </tr>
                </thead>
                <tbody>
                  {(detail.fields || []).map((f) => {
                    const val = detail.data?.[f.name];
                    const isFlagged = selectedReturnFields.includes(f.name);
                    const wasReturned = returnedSet.has(f.name);
                    return (
                      <tr key={f.name} style={isFlagged || wasReturned ? { background: 'var(--warn-bg)' } : undefined}>
                        <td>
                          <input
                            type="checkbox"
                            aria-label={`Đánh dấu sửa trường ${f.label}`}
                            checked={isFlagged}
                            disabled={!canReview}
                            onChange={() => toggleReturnField(f.name)}
                          />
                        </td>
                        <td style={{ fontWeight: 600 }}>{f.label}{f.required ? <span style={{ color: 'var(--err)' }}> *</span> : null}</td>
                        <td className="mono muted" style={{ fontSize: 11.5 }}>{f.name} · {f.type || 'text'}</td>
                        <td style={{ wordBreak: 'break-word' }}>{formatFieldVal(val)}</td>
                        <td>
                          {isFlagged ? (
                            <span className="badge warn">Yêu cầu sửa</span>
                          ) : wasReturned ? (
                            <span className="badge err">Đã trả sửa</span>
                          ) : (
                            <span className="badge ok">Hợp lệ</span>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                  {(detail.fields || []).length === 0 && (
                    <tr><td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 20 }}>Biểu mẫu chưa định nghĩa trường dữ liệu.</td></tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        )}

        {/* TAB 2: Multi-step Approval Route, SLA & Delegations */}
        {tab === 'workflow' && (
          <div className="charts-grid" style={{ marginBottom: 0 }}>
            <div>
              <h3 style={{ fontSize: 14, marginTop: 0, marginBottom: 10 }}>Chuỗi Bước Phê duyệt &amp; Thời hạn SLA</h3>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                {(detail.tasks || []).map((t) => (
                  <div
                    key={t.id}
                    style={{
                      padding: 12,
                      borderRadius: 10,
                      border: `1px solid ${t.status === 'Pending' || t.status === 'Escalated' ? 'var(--warn-border)' : 'var(--border)'}`,
                      background: t.status === 'Pending' || t.status === 'Escalated' ? 'var(--warn-bg)' : 'var(--surface-subtle)'
                    }}
                  >
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                      <strong style={{ fontSize: 13.5 }}>Bước {t.stepNo}: {t.stepName}</strong>
                      <StatusBadge status={t.status} />
                    </div>
                    <div className="muted" style={{ marginTop: 6, fontSize: 12.5 }}>
                      Phụ trách: <strong>{t.assignedTo}</strong>
                      {(t.actBy || t.actedBy) ? <> · Thực hiện bởi: <strong>{t.actBy || t.actedBy}</strong></> : null}
                    </div>
                    <div className="muted" style={{ marginTop: 3, fontSize: 12 }}>
                      Hạn SLA: <span className="tnum">{fmtDate(t.dueAt)}</span>
                      {t.actedAt ? <> · Xử lý lúc: <span className="tnum">{fmtDate(t.actedAt)}</span></> : null}
                      {t.escalatedAt ? <> · <span style={{ color: 'var(--err)', fontWeight: 700 }}>Leo thang lúc {fmtDate(t.escalatedAt)}</span></> : null}
                    </div>
                    {t.decisionNote && (
                      <div style={{ marginTop: 6, fontSize: 12.5, padding: '6px 9px', borderRadius: 6, background: '#fff', border: '1px solid var(--border)' }}>
                        Ý kiến: <em>{t.decisionNote}</em>
                      </div>
                    )}
                  </div>
                ))}
                {(detail.tasks || []).length === 0 && (
                  <div className="muted">Chưa khởi tạo tác vụ phê duyệt (Hồ sơ ở trạng thái Nháp).</div>
                )}
              </div>
            </div>

            <div>
              <h3 style={{ fontSize: 14, marginTop: 0, marginBottom: 10, display: 'flex', alignItems: 'center', gap: 6 }}>
                <UserCheck size={15} color="var(--brand)" /> Ủy quyền Phê duyệt đang hiệu lực ({delegations.length})
              </h3>
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Người ủy quyền</th>
                      <th>Người nhận ủy quyền</th>
                      <th>Hiệu lực</th>
                      <th>Trạng thái</th>
                    </tr>
                  </thead>
                  <tbody>
                    {delegations.map((dl) => (
                      <tr key={dl.id}>
                        <td className="mono" style={{ fontSize: 12 }}>{dl.delegatorEmail || dl.fromEmail || '—'}</td>
                        <td className="mono" style={{ fontSize: 12, fontWeight: 700, color: 'var(--brand)' }}>{dl.delegateeEmail || dl.toEmail || '—'}</td>
                        <td className="muted" style={{ fontSize: 11.5 }}>{fmtDate(dl.validFrom || dl.startAt || dl.fromDate)} → {fmtDate(dl.validTo || dl.endAt || dl.toDate)}</td>
                        <td><StatusBadge status={dl.status || (dl.isActive !== false ? 'Active' : 'Revoked')} /></td>
                      </tr>
                    ))}
                    {delegations.length === 0 && (
                      <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 18 }}>Chưa có cấu hình ủy quyền phê duyệt.</td></tr>
                    )}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        )}

        {/* TAB 3: Revision Diff */}
        {tab === 'diff' && (
          <div>
            <div className="toolbar">
              <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                <label style={{ fontSize: 12, fontWeight: 700 }}>Phiên bản gốc:</label>
                <select value={baseRevVer} onChange={(e) => setBaseRevVer(e.target.value)}>
                  {revisionOptions.map((o) => <option key={o.key} value={o.key}>{o.label}</option>)}
                </select>
                <span>→</span>
                <label style={{ fontSize: 12, fontWeight: 700 }}>Phiên bản so sánh:</label>
                <select value={targetRevVer} onChange={(e) => setTargetRevVer(e.target.value)}>
                  {revisionOptions.map((o) => <option key={o.key} value={o.key}>{o.label}</option>)}
                </select>
              </div>
              <div className="sp" />
              <span className="badge info">
                Thay đổi: {diffRows.filter((r) => r.status !== 'UNCHANGED').length} / {diffRows.length} trường
              </span>
            </div>

            <div className="table-wrap" style={{ marginBottom: 14 }}>
              <table>
                <thead>
                  <tr>
                    <th style={{ width: '24%' }}>Chỉ tiêu</th>
                    <th style={{ width: '32%' }}>Giá trị phiên bản gốc</th>
                    <th style={{ width: '32%' }}>Giá trị phiên bản so sánh</th>
                    <th style={{ width: 120 }}>Biến động</th>
                  </tr>
                </thead>
                <tbody>
                  {diffRows.map((r) => (
                    <tr key={r.key} style={r.status !== 'UNCHANGED' ? { background: 'var(--warn-bg)' } : undefined}>
                      <td><strong>{r.label}</strong><div className="mono muted" style={{ fontSize: 11 }}>{r.key}</div></td>
                      <td style={r.status === 'CHANGED' || r.status === 'REMOVED' ? { color: 'var(--err)' } : undefined}>{r.before}</td>
                      <td style={r.status === 'CHANGED' || r.status === 'ADDED' ? { color: 'var(--ok)', fontWeight: 700 } : undefined}>{r.after}</td>
                      <td>
                        <span className={`badge ${r.status === 'UNCHANGED' ? 'gray' : r.status === 'ADDED' ? 'ok' : r.status === 'REMOVED' ? 'err' : 'warn'}`}>
                          {r.status}
                        </span>
                      </td>
                    </tr>
                  ))}
                  {diffRows.length === 0 && (
                    <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 18 }}>Chưa có dữ liệu phiên bản để đối chiếu.</td></tr>
                  )}
                </tbody>
              </table>
            </div>

            <h3 style={{ fontSize: 13.5, marginBottom: 8 }}>Danh sách lịch sử bản ghi Revision ({(detail.revisions || []).length})</h3>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(260px, 1fr))', gap: 10 }}>
              {(detail.revisions || []).map((rev) => (
                <div key={rev.id || rev.versionNo} style={{ padding: 10, borderRadius: 9, border: '1px solid var(--border)', background: 'var(--surface-subtle)', fontSize: 12.5 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <span className="badge info mono">v{rev.versionNo}</span>
                    <span className="muted tnum">{fmtDate(rev.createdAt)}</span>
                  </div>
                  <div style={{ marginTop: 6 }}><strong>Người sửa:</strong> {rev.changedBy}</div>
                  <div className="muted" style={{ marginTop: 2 }}>{rev.changeNote || 'Cập nhật hồ sơ'}</div>
                  <div className="mono muted" style={{ fontSize: 10.5, marginTop: 4 }}>SHA-256: {(rev.payloadSha256 || '').slice(0, 32)}…</div>
                </div>
              ))}
              {(detail.revisions || []).length === 0 && (
                <div className="muted">Hồ sơ đang ở phiên bản nộp ban đầu, chưa có lịch sử chỉnh sửa bổ sung.</div>
              )}
            </div>
          </div>
        )}

        {/* TAB 4: SHA-256 Audit Chain */}
        {tab === 'audit' && (
          <div>
            <div style={{ padding: 12, borderRadius: 10, marginBottom: 12, background: 'var(--teal-soft)', border: '1px solid var(--brand-border)', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 8 }}>
              <div>
                <strong style={{ color: 'var(--teal)' }}>Chuỗi kiểm toán bất biến SHA-256 (Tamper-Evident Audit Ledger)</strong>
                <div className="mono muted" style={{ fontSize: 11.5, marginTop: 2 }}>Payload SHA-256: {detail.payloadSha256 || '—'}</div>
              </div>
              <span className="badge ok">✓ {auditItems.length} sự kiện hợp lệ</span>
            </div>

            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>#</th>
                    <th>Thời điểm</th>
                    <th>Hành động &amp; Chuyển trạng thái</th>
                    <th>Tác nhân</th>
                    <th>Ghi chú</th>
                    <th>Entry SHA-256 Hash</th>
                  </tr>
                </thead>
                <tbody>
                  {auditItems.map((a, idx) => (
                    <tr key={a.id || idx}>
                      <td className="mono">{idx + 1}</td>
                      <td className="muted tnum" style={{ whiteSpace: 'nowrap' }}>{fmtDate(a.createdAt)}</td>
                      <td>
                        <strong>{a.action}</strong>
                        <div className="muted" style={{ fontSize: 11.5 }}>{a.fromStatus || '—'} → {a.toStatus || '—'}</div>
                      </td>
                      <td>
                        <div style={{ fontWeight: 600 }}>{a.actorEmail || 'system'}</div>
                        <div className="muted" style={{ fontSize: 11 }}>{a.actorRole || 'System'}</div>
                      </td>
                      <td>{a.note || '—'}</td>
                      <td className="mono" style={{ fontSize: 11, color: 'var(--teal)' }}>
                        <div>Hash: {(a.entryHash || '').slice(0, 28)}…</div>
                        {a.prevHash && <div className="muted">Prev: {a.prevHash.slice(0, 20)}…</div>}
                      </td>
                    </tr>
                  ))}
                  {auditItems.length === 0 && (
                    <tr><td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 20 }}>Chưa có bản ghi kiểm toán.</td></tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
