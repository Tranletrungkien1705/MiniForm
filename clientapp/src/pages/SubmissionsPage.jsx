import React, { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { CheckCircle2, RotateCcw, XCircle, AlertTriangle, Printer, Shield, Ban, Send } from 'lucide-react';
import { apiFetch, downloadFile, exportTableXlsx, exportTablePdf, fmtDate, fmtVnd } from '../api';
import { DrawerBackdrop } from '../components/BackdropOverlay';
import MasterDataGrid from '../components/MasterDataGrid';
import { StatusBadge, SlaPill } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';

export default function SubmissionsPage({ inboxMode = false, notify }) {
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [forms, setForms] = useState([]);
  const [q, setQ] = useState('');
  const [formId, setFormId] = useState('');
  const [status, setStatus] = useState(inboxMode ? 'ACTIVE_PENDING' : '');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [detail, setDetail] = useState(null);
  const [note, setNote] = useState('');
  const [acting, setActing] = useState(false);
  const [searchParams, setSearchParams] = useSearchParams();

  useEffect(() => {
    setStatus(inboxMode ? 'ACTIVE_PENDING' : '');
    setPage(1);
  }, [inboxMode]);

  useEffect(() => {
    apiFetch('/api/forms?pageSize=100').then((r) => setForms(r.items || [])).catch(() => {});
  }, []);

  const load = async () => {
    try {
      const qs = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
      if (q.trim()) qs.set('q', q.trim());
      if (formId) qs.set('formId', formId);
      if (status) qs.set('status', status);
      if (inboxMode) qs.set('inboxFor', 'me');
      const res = await apiFetch('/api/submissions?' + qs.toString());
      setRows(res.items || []);
      setTotalCount(res.totalCount ?? res.count ?? 0);
    } catch (e) {
      notify?.(false, e.message);
    }
  };

  useEffect(() => { load(); }, [q, formId, status, page, pageSize, inboxMode]);

  useVinaPageExport({
    title: inboxMode ? 'Hộp thư Phê duyệt Đa cấp' : 'Sổ tổng hợp Hồ sơ nộp & Phê duyệt Đa cấp',
    onExportExcel: () => exportTableXlsx(
      inboxMode ? 'Hộp thư Phê duyệt Đa cấp' : 'Sổ Hồ sơ Nộp MiniForm',
      inboxMode ? 'HopThuPheDuyet' : 'SoHoSoNop',
      ['Mã hồ sơ', 'Biểu mẫu', 'Người nộp', 'Email', 'Bước', 'Giá trị VNĐ', 'Trạng thái', 'Người duyệt', 'Ngày nộp'],
      rows.map((r) => [r.submissionCode, `${r.formCode} - ${r.formTitle}`, r.submitterName, r.submitterEmail || '', `${r.currentStepNo}/${r.totalSteps}`, String(r.normalizedAmountVnd || 0), r.status, r.reviewer || '', fmtDate(r.submittedAt)]),
      inboxMode ? 'hop-thu-phe-duyet' : 'so-ho-so-nop'
    ),
    onExportPdf: () => exportTablePdf(
      inboxMode ? 'HỘP THƯ PHÊ DUYỆT ĐA CẤP' : 'SỔ TỔNG HỢP HỒ SƠ NỘP',
      'Danh sách hồ sơ kèm tiến độ cấp duyệt & SLA',
      ['Mã hồ sơ', 'Biểu mẫu', 'Người nộp', 'Bước', 'Giá trị', 'Trạng thái', 'Người xử lý'],
      rows.map((r) => [r.submissionCode, r.formCode, r.submitterName, `${r.currentStepNo}/${r.totalSteps}`, r.normalizedAmountVnd ? fmtVnd(r.normalizedAmountVnd) : '—', r.status, r.reviewer || '—']),
      true,
      inboxMode ? 'hop-thu-phe-duyet' : 'so-ho-so-nop'
    )
  }, [rows, inboxMode]);

  const openDetail = async (id) => {
    try {
      const d = await apiFetch(`/api/submissions/${id}`);
      setDetail(d);
      setNote('');
    } catch (e) {
      notify?.(false, e.message);
    }
  };

  useEffect(() => {
    const openId = searchParams.get('open');
    if (openId) {
      openDetail(openId);
      searchParams.delete('open');
      setSearchParams(searchParams, { replace: true });
    }
  }, []);

  const performAction = async (action) => {
    if (!detail) return;
    setActing(true);
    try {
      await apiFetch(`/api/submissions/${detail.id}/act`, {
        method: 'POST',
        body: JSON.stringify({ action, note })
      });
      notify?.(true, `Đã thực hiện "${action}" cho hồ sơ ${detail.submissionCode}.`);
      await openDetail(detail.id);
      load();
    } catch (e) {
      notify?.(false, e.message);
    } finally {
      setActing(false);
    }
  };

  const canReview = detail && ['Pending', 'Submitted', 'Level1Review', 'Level2Review', 'Level3Review', 'Escalated'].includes(detail.status);

  const sweepSla = async () => {
    try {
      const res = await apiFetch('/api/v1/workflows/sla-sweep', { method: 'POST' });
      notify?.(true, `Đã quét SLA: phát hiện & leo thang ${res.escalatedCount} hồ sơ quá hạn.`);
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  const renderFieldVal = (val) => {
    if (typeof val === 'boolean') return val ? 'Có' : 'Không';
    if (Array.isArray(val)) return val.map((r, i) => `#${i + 1}: ${Object.values(r || {}).join(' · ')}`).join(' | ') || '0 dòng';
    if (val && typeof val === 'object') return JSON.stringify(val);
    return (val ?? '—').toString();
  };

  return (
    <>
      <MasterDataGrid
        title={inboxMode ? 'Hộp thư Cần tôi duyệt (My Approval Inbox)' : 'Sổ tổng hợp Hồ sơ nộp & Phê duyệt Đa cấp'}
        subtitle={inboxMode
          ? 'Các hồ sơ đang chờ bạn thẩm định ở Cấp 1, Cấp 2 hoặc đang Leo thang SLA'
          : 'Theo dõi toàn bộ vòng đời hồ sơ: Draft → Submitted → Level1/2Review → Approved / Returned / Voided'}
        q={q}
        onSearchChange={(v) => { setQ(v); setPage(1); }}
        searchPlaceholder="Tìm mã hồ sơ, người nộp, email..."
        page={page}
        pageSize={pageSize}
        totalCount={totalCount}
        onPageChange={setPage}
        onPageSizeChange={(sz) => { setPageSize(sz); setPage(1); }}
        extraFilters={(
          <>
            <select value={formId} onChange={(e) => { setFormId(e.target.value); setPage(1); }}>
              <option value="">Tất cả biểu mẫu</option>
              {forms.map((f) => <option key={f.id} value={f.id}>{f.code} — {f.title}</option>)}
            </select>
            <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
              <option value="">Tất cả trạng thái</option>
              <option value="ACTIVE_PENDING">Đang cần xử lý</option>
              <option value="Draft">Bản nháp (Draft)</option>
              <option value="Submitted">Đã tiếp nhận</option>
              <option value="Level1Review">Duyệt Cấp 1</option>
              <option value="Level2Review">Duyệt Cấp 2</option>
              <option value="ReturnedForRevision">Trả về bổ sung</option>
              <option value="Escalated">Leo thang SLA</option>
              <option value="Approved">Đã phê duyệt</option>
              <option value="Rejected">Từ chối</option>
              <option value="Voided">Đã thu hồi (Void)</option>
            </select>
            <button type="button" className="btn warn sm" onClick={sweepSla}>
              <AlertTriangle size={14} /> Quét SLA Quá hạn
            </button>
          </>
        )}
        columns={[
          { label: 'Mã hồ sơ' },
          { label: 'Biểu mẫu' },
          { label: 'Người nộp' },
          { label: 'Cấp duyệt' },
          { label: 'Giá trị' },
          { label: 'Hạn SLA' },
          { label: 'Trạng thái' },
          { label: 'Thao tác', align: 'right' }
        ]}
        rows={rows}
        renderRow={(s) => (
          <tr key={s.id} style={{ cursor: 'pointer' }} onClick={() => openDetail(s.id)}>
            <td className="mono" style={{ fontWeight: 700, color: 'var(--brand)' }}>{s.submissionCode}</td>
            <td>
              <div className="mono" style={{ fontSize: 11.5, fontWeight: 700 }}>{s.formCode}</div>
              <div className="muted" style={{ fontSize: 11.5 }}>{s.formTitle}</div>
            </td>
            <td>
              <div style={{ fontWeight: 600 }}>{s.submitterName}</div>
              <div className="muted" style={{ fontSize: 11.5 }}>{s.submitterEmail || '—'}</div>
            </td>
            <td className="mono">Bước {s.currentStepNo || 1}/{s.totalSteps || 1}</td>
            <td className="tnum">{s.normalizedAmountVnd ? fmtVnd(s.normalizedAmountVnd) : '—'}</td>
            <td><SlaPill dueAt={s.dueAt} status={s.status} /></td>
            <td><StatusBadge status={s.status} /></td>
            <td style={{ textAlign: 'right' }} onClick={(e) => e.stopPropagation()}>
              <div style={{ display: 'inline-flex', gap: 5 }}>
                <button type="button" className="btn ghost xs" onClick={() => openDetail(s.id)}>Chi tiết &amp; Duyệt</button>
                <button
                  type="button"
                  className="btn ghost xs"
                  onClick={() => downloadFile(`/api/v1/export/submissions/${s.id}/form.pdf`, `${s.submissionCode}.pdf`).catch((e) => notify?.(false, e.message))}
                >
                  <Printer size={12} /> PDF
                </button>
              </div>
            </td>
          </tr>
        )}
      />

      {detail && (
        <DrawerBackdrop onClose={() => setDetail(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-head">
              <div>
                <div className="mono" style={{ fontSize: 12, color: 'var(--brand)', fontWeight: 700 }}>{detail.submissionCode}</div>
                <strong style={{ fontSize: 15 }}>{detail.formCode} — {detail.formTitle}</strong>
              </div>
              <div style={{ display: 'flex', gap: 8 }}>
                <button
                  type="button"
                  className="btn ghost sm"
                  onClick={() => downloadFile(`/api/v1/export/submissions/${detail.id}/form.pdf`, `${detail.submissionCode}.pdf`).catch((e) => notify?.(false, e.message))}
                >
                  <Printer size={14} /> In Phiếu PDF
                </button>
                <button type="button" className="btn ghost sm" onClick={() => setDetail(null)}>Đóng</button>
              </div>
            </div>

            <div className="drawer-body">
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginBottom: 14 }}>
                <StatusBadge status={detail.status} />
                <SlaPill dueAt={detail.dueAt} status={detail.status} />
                <span className="badge gray mono">Bước {detail.currentStepNo}/{detail.totalSteps}</span>
                {detail.normalizedAmountVnd ? <span className="badge info tnum">{fmtVnd(detail.normalizedAmountVnd)}</span> : null}
              </div>

              <div className="card" style={{ padding: 12, marginBottom: 14, background: 'var(--surface-subtle)' }}>
                <div style={{ fontSize: 12.5 }}><strong>Người nộp:</strong> {detail.submitterName} ({detail.submitterEmail || '—'})</div>
                <div style={{ fontSize: 12.5, marginTop: 4 }}><strong>Thời gian nộp:</strong> {fmtDate(detail.submittedAt)} · <strong>Hạn SLA:</strong> {fmtDate(detail.dueAt)}</div>
                {detail.payloadSha256 && (
                  <div className="mono muted" style={{ fontSize: 11, marginTop: 4 }}>SHA-256: {detail.payloadSha256.slice(0, 32)}…</div>
                )}
              </div>

              <h3 style={{ fontSize: 13.5, marginBottom: 8 }}>1. Nội dung Kê khai</h3>
              <div className="table-wrap" style={{ marginBottom: 16 }}>
                <table>
                  <thead><tr><th>Chỉ tiêu</th><th>Giá trị</th></tr></thead>
                  <tbody>
                    {(detail.fields || []).map((f) => {
                      const val = detail.data?.[f.name];
                      return (
                        <tr key={f.name}>
                          <td style={{ fontWeight: 600, width: '42%' }}>{f.label}</td>
                          <td>{renderFieldVal(val)}</td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>

              <h3 style={{ fontSize: 13.5, marginBottom: 8 }}>2. Lộ trình Phê duyệt Đa cấp</h3>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: 16 }}>
                {(detail.tasks || []).map((t) => (
                  <div key={t.id} style={{ padding: 10, borderRadius: 9, border: '1px solid var(--border)', background: t.status === 'Pending' || t.status === 'Escalated' ? 'var(--warn-bg)' : '#fff' }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                      <strong style={{ fontSize: 12.5 }}>Bước {t.stepNo}: {t.stepName}</strong>
                      <StatusBadge status={t.status} />
                    </div>
                    <div className="muted" style={{ fontSize: 12, marginTop: 4 }}>
                      Phụ trách: <strong>{t.actBy || t.actedBy || t.assignedTo}</strong> · Hạn: {fmtDate(t.dueAt)}
                    </div>
                    {t.decisionNote && <div style={{ fontSize: 12, marginTop: 4 }}>Ý kiến: <em>{t.decisionNote}</em></div>}
                  </div>
                ))}
              </div>

              {(canReview || detail.status === 'Draft' || detail.status === 'Approved') && (
                <div className="card" style={{ padding: 12, background: 'var(--brand-soft)', borderColor: 'var(--brand-border)', marginBottom: 16 }}>
                  <div style={{ fontWeight: 700, marginBottom: 6, fontSize: 13 }}>Xử lý Luồng Phê duyệt</div>
                  <textarea
                    rows={2}
                    style={{ width: '100%', marginBottom: 8 }}
                    value={note}
                    onChange={(e) => setNote(e.target.value)}
                    placeholder="Nhập ý kiến thẩm định, yêu cầu bổ sung hoặc lý do thu hồi..."
                  />
                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                    {detail.status === 'Draft' && (
                      <button type="button" className="btn sm" disabled={acting} onClick={() => performAction('Submit')}>
                        <Send size={14} /> Nộp trình duyệt
                      </button>
                    )}
                    {canReview && (
                      <>
                        <button type="button" className="btn success sm" disabled={acting} onClick={() => performAction('Approve')}>
                          <CheckCircle2 size={14} /> Phê duyệt bước này
                        </button>
                        <button type="button" className="btn warn sm" disabled={acting} onClick={() => performAction('ReturnForRevision')}>
                          <RotateCcw size={14} /> Trả về bổ sung
                        </button>
                        <button type="button" className="btn danger sm" disabled={acting} onClick={() => performAction('Reject')}>
                          <XCircle size={14} /> Từ chối
                        </button>
                        <button type="button" className="btn ghost sm" disabled={acting} onClick={() => performAction('Escalate')}>
                          <AlertTriangle size={14} /> Leo thang SLA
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

              <h3 style={{ fontSize: 13.5, marginBottom: 8, display: 'flex', alignItems: 'center', gap: 6 }}>
                <Shield size={14} color="var(--teal)" /> Nhật ký Kiểm toán Bất biến (SHA-256 Chain)
              </h3>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 6, marginBottom: 16 }}>
                {(detail.auditTrail || []).map((a) => (
                  <div key={a.id} style={{ padding: 8, borderRadius: 8, border: '1px solid var(--border)', fontSize: 12 }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                      <strong>{a.action}: {a.fromStatus} → {a.toStatus}</strong>
                      <span className="muted">{fmtDate(a.createdAt)}</span>
                    </div>
                    <div className="muted">Tác nhân: {a.actorEmail} ({a.actorRole})</div>
                    <div className="mono muted" style={{ fontSize: 10.5 }}>Hash: {a.entryHash?.slice(0, 28)}…</div>
                  </div>
                ))}
              </div>

              <h3 style={{ fontSize: 13.5, marginBottom: 8 }}>4. Lịch sử Phiên bản Dữ liệu (Submission Revisions)</h3>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                {(detail.revisions || []).length === 0 ? (
                  <div className="muted">Chưa có bản ghi phiên bản bổ sung.</div>
                ) : (detail.revisions || []).map((rev) => (
                  <div key={rev.id || rev.versionNo} style={{ padding: 8, borderRadius: 8, border: '1px solid var(--border)', background: 'var(--surface-subtle)', fontSize: 12 }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                      <span className="badge info mono">v{rev.versionNo}</span>
                      <span className="muted">{fmtDate(rev.createdAt)}</span>
                    </div>
                    <div style={{ marginTop: 4 }}><strong>Người sửa:</strong> {rev.changedBy} — {rev.changeNote || 'Cập nhật hồ sơ'}</div>
                    <div className="mono muted" style={{ fontSize: 10.5, marginTop: 2 }}>SHA256: {(rev.payloadSha256 || '').slice(0, 24)}…</div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </DrawerBackdrop>
      )}
    </>
  );
}
