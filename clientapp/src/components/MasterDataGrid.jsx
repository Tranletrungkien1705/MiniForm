import React from 'react';
import { Plus, Search, ChevronLeft, ChevronRight } from 'lucide-react';

export default function MasterDataGrid({
  title,
  subtitle,
  q,
  onSearchChange,
  searchPlaceholder = 'Tìm kiếm mã, tên...',
  page = 1,
  pageSize = 15,
  totalCount = 0,
  onPageChange,
  onPageSizeChange,
  onCreate,
  lockReason,
  createLabel = 'Thêm mới',
  onExportExcel,
  onExportPdf,
  extraFilters,
  columns = [],
  rows = [],
  renderRow,
  emptyText = 'Không có bản ghi phù hợp.'
}) {
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));

  return (
    <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
      <div style={{ padding: '16px 18px 12px', borderBottom: '1px solid #f1f5f9' }}>
        <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between', gap: 10, marginBottom: 12 }}>
          <div>
            <h2 style={{ margin: 0 }}>{title}</h2>
            {subtitle && <div className="muted">{subtitle}</div>}
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
            {lockReason && <span className="badge gray" role="note">{lockReason}</span>}
            {onCreate && !lockReason && (
              <button type="button" className="btn sm" onClick={onCreate}>
                <Plus size={15} /> {createLabel}
              </button>
            )}
          </div>
        </div>

        <div className="toolbar" style={{ marginBottom: 0 }}>
          <div style={{ position: 'relative', minWidth: 250, flex: '1 1 260px', maxWidth: 380 }}>
            <Search size={14} style={{ position: 'absolute', left: 10, top: '50%', transform: 'translateY(-50%)', color: 'var(--text-muted)' }} />
            <input
              style={{ width: '100%', paddingLeft: 32 }}
              value={q}
              onChange={(e) => onSearchChange?.(e.target.value)}
              placeholder={searchPlaceholder}
            />
          </div>
          {extraFilters}
          <div className="sp" />
          <span className="muted tnum">Tổng: <strong>{totalCount}</strong> bản ghi</span>
        </div>
      </div>

      <div className="table-wrap" style={{ border: 'none', borderRadius: 0 }}>
        <table>
          <thead>
            <tr>
              {columns.map((c, idx) => (
                <th key={idx} style={c.align === 'right' ? { textAlign: 'right' } : undefined}>{c.label}</th>
              ))}
            </tr>
          </thead>
          <tbody
            title="Nhấp đúp vào dòng để mở chi tiết / chỉnh sửa"
            onDoubleClick={(e) => {
              if (e.target.closest('button, a, input, select, textarea')) return;
              const tr = e.target.closest('tr');
              if (!tr) return;
              const editBtn = Array.from(tr.querySelectorAll('button')).find((b) => /sửa|chi tiết|xem/i.test(b.textContent || b.title || ''))
                || tr.querySelector('button');
              editBtn?.click();
            }}
          >
            {rows.length === 0 ? (
              <tr>
                <td colSpan={columns.length} style={{ textAlign: 'center', padding: 28 }} className="muted">
                  {emptyText}
                </td>
              </tr>
            ) : rows.map((row, idx) => renderRow(row, idx))}
          </tbody>
        </table>
      </div>

      <div className="pagination-bar">
        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <span className="muted">Hiển thị</span>
          <select value={pageSize} onChange={(e) => onPageSizeChange?.(Number(e.target.value))} style={{ padding: '4px 8px' }}>
            <option value={15}>15 dòng</option>
            <option value={25}>25 dòng</option>
            <option value={50}>50 dòng</option>
          </select>
          <span className="muted tnum">Trang {page} / {totalPages} · Tổng {totalCount} bản ghi</span>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <button type="button" className="btn ghost xs" disabled={page <= 1} onClick={() => onPageChange?.(page - 1)}>
            <ChevronLeft size={14} /> Trước
          </button>
          <button type="button" className="btn ghost xs" disabled={page >= totalPages} onClick={() => onPageChange?.(page + 1)}>
            Sau <ChevronRight size={14} />
          </button>
        </div>
      </div>
    </div>
  );
}
