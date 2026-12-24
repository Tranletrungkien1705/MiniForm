import React, { useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { AlertTriangle, Printer } from 'lucide-react';
import { apiFetch, downloadFile, exportTableXlsx, exportTablePdf, fmtDate, fmtVnd } from '../api';
import MasterDataGrid from '../components/MasterDataGrid';
import { StatusBadge, SlaPill } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';

export default function SubmissionsPage({ inboxMode = false, notify }) {
  const navigate = useNavigate();
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [forms, setForms] = useState([]);
  const [q, setQ] = useState('');
  const [searchParams, setSearchParams] = useSearchParams();
  const [formId, setFormId] = useState(searchParams.get('formId') || '');
  const [status, setStatus] = useState(inboxMode ? 'ACTIVE_PENDING' : '');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);

  useEffect(() => {
    setStatus(inboxMode ? 'ACTIVE_PENDING' : '');
    setPage(1);
  }, [inboxMode]);

  useEffect(() => {
    apiFetch('/api/forms?pageSize=100')
      .then((r) => setForms(r.items || []))
      .catch((err) => notify?.(false, err?.message || 'Không tải được danh sách biểu mẫu.'));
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

  const openDetail = (id) => {
    navigate(`/submissions/${id}`);
  };

  useEffect(() => {
    const openId = searchParams.get('open');
    if (openId) {
      searchParams.delete('open');
      setSearchParams(searchParams, { replace: true });
      navigate(`/submissions/${openId}`, { replace: true });
    }
  }, []);

  const sweepSla = async () => {
    try {
      const res = await apiFetch('/api/v1/workflows/sla-sweep', { method: 'POST' });
      notify?.(true, `Đã quét SLA: phát hiện & leo thang ${res.escalatedCount} hồ sơ quá hạn.`);
      load();
    } catch (e) { notify?.(false, e.message); }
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
          <tr key={s.id} data-no-row-detail="true" style={{ cursor: 'pointer' }} onClick={() => openDetail(s.id)}>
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
    </>
  );
}
