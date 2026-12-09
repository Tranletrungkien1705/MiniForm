import React, { useEffect, useState } from 'react';
import { Plus, FileText, XCircle, Printer } from 'lucide-react';
import { apiFetch, downloadFile, exportTableXlsx, exportTablePdf, fmtDate } from '../api';
import { DrawerBackdrop, ModalBackdrop } from '../components/BackdropOverlay';
import MasterDataGrid from '../components/MasterDataGrid';
import { StatusBadge } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';

export default function SerialTemplatesPage({ notify }) {
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [showNew, setShowNew] = useState(false);
  const [newForm, setNewForm] = useState({ templateNo: '', symbol: '', formType: 'Invoice', fromNo: 1, toNo: 1000 });
  const [drawer, setDrawer] = useState(null);
  const [refNo, setRefNo] = useState('');
  const [cancelTarget, setCancelTarget] = useState(null);
  const [cancelReason, setCancelReason] = useState('');
  const [replacedBySerial, setReplacedBySerial] = useState('');

  const load = async () => {
    try {
      const res = await apiFetch(`/api/templates?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount ?? res.count ?? 0);
    } catch (e) { notify?.(false, e.message); }
  };

  useEffect(() => { load(); }, [q, page, pageSize]);

  useVinaPageExport({
    title: 'Danh mục Dải số Phôi & Ấn chỉ Tuần tự (BC26)',
    onExportExcel: () => exportTableXlsx(
      'Đối soát Dải số Phôi & Ấn chỉ',
      'PhoiAnChi',
      ['Mẫu số', 'Ký hiệu', 'Loại', 'Từ số', 'Đến số', 'Số tiếp theo', 'Đã dùng', 'Đã hủy', 'Còn lại', 'Trạng thái'],
      rows.map((r) => [r.templateNo, r.symbol, r.formType, String(r.fromNo), String(r.toNo), String(r.nextNo), String(r.used), String(r.cancelled), String(r.remaining), r.status]),
      'danh-muc-phoi-an-chi-bc26'
    ),
    onExportPdf: () => exportTablePdf(
      'BÁO CÁO ĐỐI SOÁT ẤN CHỈ & PHÔI CHỨNG TỪ (BC26)',
      'Tình hình phát hành, cấp phát và hủy phôi tuần tự',
      ['Mẫu số', 'Ký hiệu', 'Loại', 'Từ - Đến', 'Đã dùng', 'Hủy', 'Còn lại', 'Trạng thái'],
      rows.map((r) => [r.templateNo, r.symbol, r.formType, `${r.fromNo}-${r.toNo}`, String(r.used), String(r.cancelled), String(r.remaining), r.status]),
      true,
      'danh-muc-phoi-an-chi-bc26'
    )
  }, [rows]);

  const openReport = async (id) => {
    try {
      const rep = await apiFetch(`/api/templates/${id}/report`);
      setDrawer(rep);
    } catch (e) { notify?.(false, e.message); }
  };

  const registerTemplate = async () => {
    try {
      await apiFetch('/api/templates', { method: 'POST', body: JSON.stringify(newForm) });
      notify?.(true, `Đã phát hành dải phôi ${newForm.templateNo} - ${newForm.symbol}.`);
      setShowNew(false);
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  const allocate = async (id) => {
    try {
      const res = await apiFetch(`/api/templates/${id}/allocate`, { method: 'POST', body: JSON.stringify({ refNo }) });
      notify?.(true, `Đã cấp số phôi ${res.serial}${res.lowStockAlert ? ' (Cảnh báo sắp cạn phôi!)' : ''}`);
      setRefNo('');
      openReport(id);
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  const confirmCancel = async () => {
    if (!cancelTarget) return;
    try {
      await apiFetch(`/api/templates/${drawer.id}/cancel/${cancelTarget}`, {
        method: 'POST',
        body: JSON.stringify({
          reason: cancelReason || 'Hủy phôi hỏng / sai thông tin',
          replacedBySerial: replacedBySerial.trim() || null
        })
      });
      notify?.(true, `Đã hủy số phôi #${cancelTarget}.`);
      setCancelTarget(null);
      setCancelReason('');
      setReplacedBySerial('');
      openReport(drawer.id);
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  return (
    <>
      <MasterDataGrid
        title="Danh mục Dải số Phôi & Ấn chỉ Tuần tự (Form Templates)"
        subtitle="Đăng ký phát hành mẫu số, cấp số tuần tự an toàn concurrency, hủy số có lý do & cảnh báo cạn phôi < 15%"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        onCreate={() => setShowNew(true)}
        createLabel="Phát hành dải phôi"
        columns={[{ label: 'Mẫu số & Ký hiệu' }, { label: 'Loại chứng từ' }, { label: 'Dải số' }, { label: 'Số tiếp theo' }, { label: 'Đã cấp / Hủy' }, { label: 'Còn lại' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => {
          const low = r.total > 0 && (r.remaining * 100 / r.total) <= (r.lowStockThresholdPct || 15);
          return (
            <tr key={r.id}>
              <td>
                <div className="mono" style={{ fontWeight: 700, color: 'var(--brand)' }}>{r.templateNo}</div>
                <div className="mono muted">Ký hiệu: <strong>{r.symbol}</strong></div>
              </td>
              <td><span className="badge info">{r.formType || 'Invoice'}</span></td>
              <td className="mono">{r.fromNo} → {r.toNo} ({r.total})</td>
              <td className="mono"><strong>{r.nextNo}</strong></td>
              <td className="tnum"><span style={{ color: 'var(--ok)', fontWeight: 700 }}>{r.used}</span> / <span style={{ color: 'var(--err)' }}>{r.cancelled}</span></td>
              <td className="tnum"><strong>{r.remaining}</strong> {low && <span className="badge err">Sắp cạn</span>}</td>
              <td><StatusBadge status={r.status} /></td>
              <td style={{ textAlign: 'right' }}>
                <div style={{ display: 'inline-flex', gap: 5 }}>
                  <button type="button" className="btn ghost xs" onClick={() => openReport(r.id)}>
                    <FileText size={12} /> Cấp số &amp; Sổ chi tiết
                  </button>
                  <button type="button" className="btn ghost xs" onClick={() => downloadFile(`/api/v1/export/templates/${r.id}/ledger.pdf`, `so-phoi-${r.symbol}.pdf`).catch((e) => notify?.(false, e.message))}>
                    <Printer size={12} /> Sổ PDF
                  </button>
                </div>
              </td>
            </tr>
          );
        }}
      />

      {showNew && (
        <ModalBackdrop onClose={() => setShowNew(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head"><strong>Phát hành Dải số Phôi mới</strong><button type="button" className="btn ghost xs" onClick={() => setShowNew(false)}>Đóng</button></div>
            <div className="modal-body">
              <div className="form-grid">
                <div className="field-group"><label>Mẫu số *</label><input value={newForm.templateNo} onChange={(e) => setNewForm({ ...newForm, templateNo: e.target.value })} placeholder="01GTKT0/005" /></div>
                <div className="field-group"><label>Ký hiệu *</label><input value={newForm.symbol} onChange={(e) => setNewForm({ ...newForm, symbol: e.target.value })} placeholder="C26TBB" /></div>
                <div className="field-group">
                  <label>Loại ấn chỉ</label>
                  <select value={newForm.formType} onChange={(e) => setNewForm({ ...newForm, formType: e.target.value })}>
                    <option value="Invoice">Invoice</option><option value="DeliveryNote">DeliveryNote</option><option value="Receipt">Receipt</option><option value="Contract">Contract</option>
                  </select>
                </div>
                <div className="field-group"><label>Từ số</label><input type="number" value={newForm.fromNo} onChange={(e) => setNewForm({ ...newForm, fromNo: Number(e.target.value) })} /></div>
                <div className="field-group"><label>Đến số</label><input type="number" value={newForm.toNo} onChange={(e) => setNewForm({ ...newForm, toNo: Number(e.target.value) })} /></div>
              </div>
              <button type="button" className="btn sm" onClick={registerTemplate}><Plus size={14} /> Xác nhận phát hành</button>
            </div>
          </div>
        </ModalBackdrop>
      )}

      {drawer && (
        <DrawerBackdrop onClose={() => setDrawer(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-head">
              <div>
                <div className="mono" style={{ color: 'var(--brand)', fontWeight: 700 }}>{drawer.templateNo} · {drawer.symbol}</div>
                <strong>Sổ Cấp phát &amp; Hủy Phôi Tuần tự</strong>
              </div>
              <div style={{ display: 'flex', gap: 6 }}>
                <button type="button" className="btn ghost sm" onClick={() => downloadFile(`/api/v1/export/templates/${drawer.id}/ledger.pdf`, `so-phoi-${drawer.symbol}.pdf`).catch((e) => notify?.(false, e.message))}>
                  <Printer size={14} /> In Sổ Phôi PDF
                </button>
                <button type="button" className="btn ghost sm" onClick={() => setDrawer(null)}>Đóng</button>
              </div>
            </div>
            <div className="drawer-body">
              <div className="card" style={{ background: 'var(--brand-soft)', borderColor: 'var(--brand-border)' }}>
                <div style={{ fontWeight: 700, marginBottom: 8 }}>Cấp số phôi tiếp theo (#{drawer.nextNo})</div>
                <div style={{ display: 'flex', gap: 8 }}>
                  <input style={{ flex: 1 }} value={refNo} onChange={(e) => setRefNo(e.target.value)} placeholder="Số chứng từ tham chiếu (VD: HD-2026-0199)" />
                  <button type="button" className="btn sm" disabled={drawer.status !== 'Active'} onClick={() => allocate(drawer.id)}>Cấp số ngay</button>
                </div>
              </div>

              <div className="table-wrap">
                <table>
                  <thead><tr><th>Serial</th><th>Trạng thái</th><th>Chứng từ</th><th>Thời gian</th><th></th></tr></thead>
                  <tbody>
                    {(drawer.recent || []).map((it) => (
                      <tr key={it.no}>
                        <td className="mono" style={{ fontWeight: 700 }}>{it.serial}</td>
                        <td><StatusBadge status={it.status} /></td>
                        <td className="mono">{it.refNo || '—'}{it.cancelReason ? <div className="muted">{it.cancelReason}</div> : null}</td>
                        <td className="muted tnum">{fmtDate(it.at)}</td>
                        <td style={{ textAlign: 'right' }}>
                          {it.status === 'Used' && (
                            <button type="button" className="btn danger xs" onClick={() => setCancelTarget(it.no)}>
                              <XCircle size={12} /> Hủy số
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>

              {cancelTarget !== null && (
                <div className="card" style={{ marginTop: 12, borderColor: 'var(--err)' }}>
                  <strong style={{ color: 'var(--err)' }}>Hủy số phôi #{cancelTarget}</strong>
                  <div className="form-grid" style={{ marginTop: 8 }}>
                    <input value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} placeholder="Lý do hủy (Sai MST, hỏng phôi...)" />
                    <input value={replacedBySerial} onChange={(e) => setReplacedBySerial(e.target.value)} placeholder="Số Serial thay thế (VD: C22TAA-0000012)" />
                  </div>
                  <button type="button" className="btn danger sm" onClick={confirmCancel}>Xác nhận hủy số</button>
                </div>
              )}
            </div>
          </div>
        </DrawerBackdrop>
      )}
    </>
  );
}
