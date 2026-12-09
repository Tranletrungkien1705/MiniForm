import React, { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Edit3, Globe, Archive, CheckCircle, PauseCircle, History, FileDown, Printer } from 'lucide-react';
import { apiFetch, downloadFile, exportTablePdf, exportTableXlsx, fmtDate } from '../api';
import { ModalBackdrop } from '../components/BackdropOverlay';
import MasterDataGrid from '../components/MasterDataGrid';
import { StatusBadge } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';

export default function FormsListPage({ notify }) {
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [versionsModal, setVersionsModal] = useState(null);
  const navigate = useNavigate();

  const load = async () => {
    try {
      const qs = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
      if (q.trim()) qs.set('q', q.trim());
      if (status) qs.set('status', status);
      const res = await apiFetch('/api/forms?' + qs.toString());
      setRows(res.items || []);
      setTotalCount(res.totalCount ?? res.count ?? 0);
    } catch (e) {
      notify?.(false, e.message);
    }
  };

  useEffect(() => { load(); }, [q, status, page, pageSize]);

  useVinaPageExport({
    title: 'Danh mục Biểu mẫu Động & Phiên bản',
    onExportExcel: () => exportTableXlsx(
      'Danh mục Biểu mẫu Động & Phiên bản',
      'DanhMucBieuMau',
      ['Mã biểu mẫu', 'Tiêu đề', 'Danh mục', 'Đơn vị', 'Quy trình', 'Số trường', 'Phiên bản', 'Link công khai', 'Tổng hồ sơ', 'Chờ duyệt', 'Trạng thái'],
      rows.map((f) => [
        f.code, f.title, f.category, f.orgUnitName || 'Toàn hệ thống', f.workflowName || '1 cấp mặc định',
        String(f.fieldCount), `v${f.version}`, `/f/${f.publicSlug}`, String(f.submissionsCount), String(f.pendingCount), f.status
      ]),
      'danh-muc-bieu-mau-dong'
    ),
    onExportPdf: () => exportTablePdf(
      'DANH MỤC BIỂU MẪU ĐỘNG & PHIÊN BẢN',
      `Tổng ${rows.length} biểu mẫu theo bộ lọc hiện tại`,
      ['Mã biểu mẫu', 'Tiêu đề', 'Danh mục', 'Quy trình', 'Trường', 'Phiên bản', 'Hồ sơ', 'Trạng thái'],
      rows.map((f) => [
        f.code, f.title, f.category, f.workflowName || '1 cấp', String(f.fieldCount), `v${f.version}`, `${f.submissionsCount} (${f.pendingCount} chờ)`, f.status
      ]),
      true,
      'danh-muc-bieu-mau-dong'
    )
  }, [rows]);

  const actForm = async (id, action, msg) => {
    try {
      await apiFetch(`/api/forms/${id}/${action}`, { method: 'POST' });
      notify?.(true, msg);
      load();
    } catch (e) {
      notify?.(false, e.message);
    }
  };

  const openVersions = async (f) => {
    try {
      const res = await apiFetch(`/api/forms/${f.id}/versions`);
      setVersionsModal({ form: f, items: res.items || [] });
    } catch (e) {
      notify?.(false, e.message);
    }
  };

  return (
    <>
      <MasterDataGrid
        title="Danh mục Biểu mẫu Động & Phiên bản"
        subtitle="Quản trị cấu trúc trường, quy tắc điều kiện, quy trình duyệt mặc định và liên kết công khai /f/:slug"
        q={q}
        onSearchChange={(val) => { setQ(val); setPage(1); }}
        searchPlaceholder="Tìm mã biểu mẫu, tiêu đề, danh mục, slug..."
        page={page}
        pageSize={pageSize}
        totalCount={totalCount}
        onPageChange={setPage}
        onPageSizeChange={(sz) => { setPageSize(sz); setPage(1); }}
        onCreate={() => navigate('/designer')}
        createLabel="Thiết kế biểu mẫu mới"
        extraFilters={(
          <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
            <option value="">Tất cả trạng thái</option>
            <option value="Published">Đang phát hành (Published)</option>
            <option value="Draft">Bản nháp (Draft)</option>
            <option value="Suspended">Tạm ngưng (Suspended)</option>
            <option value="Archived">Lưu trữ (Archived)</option>
          </select>
        )}
        columns={[
          { label: 'Mã & Tiêu đề' },
          { label: 'Danh mục & Đơn vị' },
          { label: 'Quy trình duyệt' },
          { label: 'Trường / Logic' },
          { label: 'Link Công khai' },
          { label: 'Hồ sơ' },
          { label: 'Trạng thái' },
          { label: 'Thao tác', align: 'right' }
        ]}
        rows={rows}
        renderRow={(f) => (
          <tr key={f.id}>
            <td>
              <div className="mono" style={{ fontWeight: 700, color: 'var(--brand)' }}>{f.code} <span className="badge gray">v{f.version}</span></div>
              <div style={{ fontWeight: 600 }}>{f.title}</div>
            </td>
            <td>
              <div>{f.category}</div>
              <div className="muted" style={{ fontSize: 11.5 }}>{f.orgUnitName || 'Toàn hệ thống'}</div>
            </td>
            <td style={{ fontSize: 12.5 }}>{f.workflowName || '1 cấp mặc định'}</td>
            <td>
              <span className="tnum"><strong>{f.fieldCount}</strong> trường</span>
              {f.hasConditionalLogic && <div><span className="badge info" style={{ fontSize: 10 }}>Rẽ nhánh ĐK</span></div>}
            </td>
            <td>
              <button
                type="button"
                className="btn ghost xs mono"
                onClick={() => navigate(`/f/${f.publicSlug}`)}
                title="Mở trang điền công khai"
              >
                <Globe size={12} /> /f/{f.publicSlug}
              </button>
            </td>
            <td className="tnum">
              <div><strong>{f.submissionsCount}</strong> tổng</div>
              <div className="muted" style={{ fontSize: 11.5 }}>{f.pendingCount} chờ duyệt</div>
            </td>
            <td><StatusBadge status={f.status} /></td>
            <td style={{ textAlign: 'right' }}>
              <div style={{ display: 'inline-flex', gap: 5, flexWrap: 'wrap', justifyContent: 'flex-end' }}>
                <button type="button" className="btn ghost xs" onClick={() => navigate(`/designer/${f.id}`)} title="Sửa cấu trúc biểu mẫu">
                  <Edit3 size={12} /> Sửa
                </button>
                <button type="button" className="btn ghost xs" onClick={() => openVersions(f)} title="Lịch sử phiên bản">
                  <History size={12} /> v{f.version}
                </button>
                {f.status !== 'Published' && (
                  <button type="button" className="btn success xs" onClick={() => actForm(f.id, 'publish', `Đã phát hành ${f.code}`)}>
                    <CheckCircle size={12} /> Publish
                  </button>
                )}
                {f.status === 'Published' && (
                  <button type="button" className="btn warn xs" onClick={() => actForm(f.id, 'suspend', `Đã tạm ngưng ${f.code}`)}>
                    <PauseCircle size={12} /> Ngưng
                  </button>
                )}
                {f.status !== 'Archived' && (
                  <button type="button" className="btn ghost xs" onClick={() => actForm(f.id, 'archive', `Đã lưu trữ ${f.code}`)} title="Lưu trữ">
                    <Archive size={12} />
                  </button>
                )}
                <button
                  type="button"
                  className="btn ghost xs"
                  onClick={() => downloadFile(`/api/v1/export/forms/${f.id}/summary.pdf`, `${f.code}-summary.pdf`).catch((e) => notify?.(false, e.message))}
                  title="Tải PDF tổng hợp biểu mẫu"
                >
                  <Printer size={12} /> PDF
                </button>
                <button
                  type="button"
                  className="btn ghost xs"
                  onClick={() => downloadFile(`/api/forms/${f.id}/export-csv`, `${f.code}.csv`).catch((e) => notify?.(false, e.message))}
                  title="Xuất CSV"
                >
                  <FileDown size={12} /> CSV
                </button>
              </div>
            </td>
          </tr>
        )}
      />

      {versionsModal && (
        <ModalBackdrop onClose={() => setVersionsModal(null)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <strong>Lịch sử Phiên bản Bất biến — {versionsModal.form.code}</strong>
              <button type="button" className="btn ghost xs" onClick={() => setVersionsModal(null)}>Đóng</button>
            </div>
            <div className="modal-body">
              <p className="muted" style={{ marginTop: 0 }}>
                Mỗi lần sửa biểu mẫu đã phát hành sẽ tạo phiên bản mới độc lập. Hồ sơ cũ luôn giữ nguyên bản chụp schema tại thời điểm nộp.
              </p>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                {versionsModal.items.map((v) => (
                  <div key={v.id} style={{ padding: 12, borderRadius: 10, border: '1px solid var(--border)', background: 'var(--surface-subtle)' }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                      <strong>Phiên bản v{v.versionNo}</strong>
                      <StatusBadge status={v.isPublished ? 'Published' : 'Draft'} />
                    </div>
                    <div style={{ fontSize: 12.5, marginTop: 4 }}>{v.changeSummary || 'Cập nhật cấu trúc trường'}</div>
                    <div className="muted" style={{ fontSize: 11.5, marginTop: 4 }}>
                      Số trường: {v.fieldCount} · Tạo bởi: {v.createdBy} · {fmtDate(v.createdAt)}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </ModalBackdrop>
      )}
    </>
  );
}
