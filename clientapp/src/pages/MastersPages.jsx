import React, { useEffect, useState } from 'react';
import { Edit3, Trash2, Plus } from 'lucide-react';
import { apiFetch, exportTableXlsx, exportTablePdf, fmtDate, fmtVnd, isAdmin, isManager, isMe } from '../api';
import { ModalBackdrop } from '../components/BackdropOverlay';
import MasterDataGrid from '../components/MasterDataGrid';
import { StatusBadge } from '../components/StatusBadge';
import { useVinaPageExport, useVinaI18n } from '../vinacore-ui';

// Danh mục vai trò: nhãn mặc định tiếng Việt, có thể ghi đè qua từ điển i18n (khóa role.<Mã>)
const ROLE_OPTIONS = [
  ['SystemTenantAdmin', 'Quản trị hệ thống'],
  ['FinanceController', 'Kiểm soát tài chính'],
  ['DepartmentApprover', 'Người duyệt phòng ban'],
  ['Auditor', 'Kiểm toán nội bộ'],
];

function RoleOptions() {
  const { t } = useVinaI18n();
  return ROLE_OPTIONS.map(([value, label]) => <option key={value} value={value}>{t(`role.${value}`, label)}</option>);
}

function CrudModal({ title, onClose, onSave, saving, children }) {
  const { t } = useVinaI18n();
  return (
    <ModalBackdrop onClose={onClose}>
      <div className="modal" onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          <strong>{title}</strong>
          <button type="button" className="btn ghost xs" onClick={onClose}>{t('common.close', 'Đóng')}</button>
        </div>
        <div className="modal-body">
          {children}
          <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 14 }}>
            <button type="button" className="btn ghost sm" onClick={onClose}>{t('common.cancel', 'Hủy')}</button>
            <button type="button" className="btn sm" disabled={saving} onClick={onSave}>
              {saving ? t('common.saving', 'Đang lưu...') : t('common.save', 'Lưu thay đổi')}
            </button>
          </div>
        </div>
      </div>
    </ModalBackdrop>
  );
}

export function FormCategoriesPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/categories?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/categories/${editing.id}` : '/api/v1/masters/categories';
      await apiFetch(url, { method: editing.id ? 'PUT' : 'POST', body: JSON.stringify(editing) });
      notify?.(true, 'Đã lưu Nhóm biểu mẫu.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  const remove = async (id) => {
    try {
      await apiFetch(`/api/v1/masters/categories/${id}`, { method: 'DELETE' });
      notify?.(true, 'Đã xóa nhóm biểu mẫu.');
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  useVinaPageExport({
    title: 'Danh mục Nhóm Biểu mẫu',
    onExportExcel: () => exportTableXlsx('Danh mục Nhóm Biểu mẫu', 'NhomBieuMau', ['Mã', 'Tên nhóm', 'SLA mặc định (h)', 'Lưu trữ (ngày)', 'Số biểu mẫu', 'Trạng thái'], rows.map((r) => [r.code, r.name, String(r.defaultSlaHours), String(r.retentionDays), String(r.formsCount), r.isActive ? 'Hoạt động' : 'Ngưng']), 'nhom-bieu-mau'),
    onExportPdf: () => exportTablePdf('DANH MỤC NHÓM BIỂU MẪU', 'Phân loại nghiệp vụ & SLA mặc định', ['Mã', 'Tên nhóm', 'SLA (giờ)', 'Lưu trữ (ngày)', 'Số biểu mẫu', 'Trạng thái'], rows.map((r) => [r.code, r.name, `${r.defaultSlaHours}h`, `${r.retentionDays}d`, String(r.formsCount), r.isActive ? 'Hoạt động' : 'Ngưng']), false, 'nhom-bieu-mau')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Danh mục Nhóm Biểu mẫu (Form Categories)"
        subtitle="Phân nhóm biểu mẫu theo nghiệp vụ, SLA mặc định và thời hạn lưu trữ (Retention)"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa danh mục.'}
        onCreate={() => setEditing({ code: '', name: '', colorHex: '#4f46e5', defaultSlaHours: 24, retentionDays: 1825, sortOrder: rows.length + 1, isActive: true })}
        columns={[{ label: 'Mã nhóm' }, { label: 'Tên nhóm' }, { label: 'SLA mặc định' }, { label: 'Lưu trữ' }, { label: 'Số biểu mẫu' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.code}</td>
            <td><span style={{ display: 'inline-block', width: 10, height: 10, borderRadius: 3, background: r.colorHex, marginRight: 8 }} /><strong>{r.name}</strong></td>
            <td className="tnum">{r.defaultSlaHours} giờ</td>
            <td className="tnum">{r.retentionDays} ngày</td>
            <td className="tnum"><strong>{r.formsCount}</strong></td>
            <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <><button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r })}><Edit3 size={12} /> Sửa</button>{' '}
              <button type="button" className="btn ghost xs" onClick={() => remove(r.id)}><Trash2 size={12} /></button></>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title={editing.id ? 'Cập nhật Nhóm biểu mẫu' : 'Thêm Nhóm biểu mẫu'} onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã nhóm *</label><input value={editing.code} onChange={(e) => setEditing({ ...editing, code: e.target.value })} /></div>
            <div className="field-group"><label>Tên nhóm *</label><input value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} /></div>
            <div className="field-group"><label>SLA mặc định (giờ)</label><input type="number" value={editing.defaultSlaHours} onChange={(e) => setEditing({ ...editing, defaultSlaHours: Number(e.target.value) })} /></div>
            <div className="field-group"><label>Lưu trữ (ngày)</label><input type="number" value={editing.retentionDays} onChange={(e) => setEditing({ ...editing, retentionDays: Number(e.target.value) })} /></div>
          </div>
          <div className="form-grid">
            <div className="field-group"><label>Màu nhãn (Hex)</label><input type="color" value={editing.colorHex} onChange={(e) => setEditing({ ...editing, colorHex: e.target.value })} style={{ height: 36 }} /></div>
            <div className="field-group"><label>Thứ tự</label><input type="number" value={editing.sortOrder} onChange={(e) => setEditing({ ...editing, sortOrder: Number(e.target.value) })} /></div>
          </div>
        </CrudModal>
      )}
    </>
  );
}

export function OrgUnitsPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/org-units?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/org-units/${editing.id}` : '/api/v1/masters/org-units';
      await apiFetch(url, { method: editing.id ? 'PUT' : 'POST', body: JSON.stringify(editing) });
      notify?.(true, 'Đã lưu Đơn vị / Phòng ban.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  useVinaPageExport({
    title: 'Danh mục Phòng ban & Nhóm Duyệt',
    onExportExcel: () => exportTableXlsx('Danh mục Phòng ban & Nhóm duyệt', 'PhongBan', ['Mã đơn vị', 'Tên đơn vị', 'Loại', 'Pháp nhân', 'MST', 'Địa chỉ', 'Trung tâm chi phí', 'Quản lý', 'Hạn mức tháng VNĐ', 'Trạng thái'], rows.map((r) => [r.unitCode, r.unitName, r.unitType, r.legalEntityName || '', r.taxCode || '', r.address || '', r.costCenterCode || '', r.managerEmail || '', String(r.monthlyBudgetLimitVnd), r.isActive ? 'Hoạt động' : 'Ngưng']), 'phong-ban-nhom-duyet'),
    onExportPdf: () => exportTablePdf('DANH MỤC PHÒNG BAN & NHÓM DUYỆT', 'Cơ cấu tổ chức & hạn mức ngân sách', ['Mã', 'Tên đơn vị', 'Loại', 'Trung tâm chi phí', 'Quản lý', 'Hạn mức tháng'], rows.map((r) => [r.unitCode, r.unitName, r.unitType, r.costCenterCode || 'Chưa gán', r.managerEmail || 'Chưa gán', fmtVnd(r.monthlyBudgetLimitVnd)]), true, 'phong-ban-nhom-duyet')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Danh mục Phòng ban, Đơn vị & Nhóm Duyệt (Departments / Approver Groups)"
        subtitle="Cơ cấu tổ chức, trung tâm chi phí, người quản lý và hạn mức ngân sách tháng"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa đơn vị.'}
        onCreate={() => setEditing({ unitCode: '', unitName: '', unitType: 'Department', costCenterCode: '', managerEmail: '', address: '', legalEntityName: '', taxCode: '', legalRepresentative: '', networkCode: '', monthlyBudgetLimitVnd: 100000000, isActive: true })}
        columns={[{ label: 'Mã đơn vị' }, { label: 'Tên phòng ban / Nhóm' }, { label: 'Loại' }, { label: 'Pháp nhân / MST' }, { label: 'Địa chỉ' }, { label: 'Trung tâm chi phí' }, { label: 'Email Quản lý' }, { label: 'Hạn mức tháng', align: 'right' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.unitCode}</td>
            <td style={{ fontWeight: 600 }}>{r.unitName}</td>
            <td><span className="badge info">{r.unitType}</span></td>
            <td>{r.legalEntityName || '—'}{r.taxCode ? <span className="muted mono"> · {r.taxCode}</span> : null}</td>
            <td>{r.address || '—'}</td>
            <td className="mono">{r.costCenterCode || '—'}</td>
            <td className="mono">{r.managerEmail || '—'}</td>
            <td className="tnum" style={{ textAlign: 'right', fontWeight: 700 }}>{fmtVnd(r.monthlyBudgetLimitVnd)}</td>
            <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r })}><Edit3 size={12} /> Sửa</button>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title={editing.id ? 'Cập nhật Phòng ban / Nhóm duyệt' : 'Thêm Phòng ban / Nhóm duyệt'} onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã đơn vị *</label><input value={editing.unitCode} onChange={(e) => setEditing({ ...editing, unitCode: e.target.value })} /></div>
            <div className="field-group"><label>Tên đơn vị *</label><input value={editing.unitName} onChange={(e) => setEditing({ ...editing, unitName: e.target.value })} /></div>
            <div className="field-group">
              <label>Loại đơn vị</label>
              <select value={editing.unitType} onChange={(e) => setEditing({ ...editing, unitType: e.target.value })}>
                <option value="Department">Department (Phòng ban)</option>
                <option value="ApproverGroup">ApproverGroup (Nhóm duyệt)</option>
                <option value="Branch">Branch (Chi nhánh)</option>
                <option value="Warehouse">Warehouse (Kho vận)</option>
                <option value="Showroom">Showroom</option>
                <option value="Company">Company</option>
              </select>
            </div>
            <div className="field-group"><label>Mã trung tâm chi phí</label><input value={editing.costCenterCode || ''} onChange={(e) => setEditing({ ...editing, costCenterCode: e.target.value })} /></div>
            <div className="field-group"><label>Email Quản lý</label><input value={editing.managerEmail || ''} onChange={(e) => setEditing({ ...editing, managerEmail: e.target.value })} /></div>
            <div className="field-group"><label>Pháp nhân</label><input value={editing.legalEntityName || ''} onChange={(e) => setEditing({ ...editing, legalEntityName: e.target.value })} /></div>
            <div className="field-group"><label>Mã số thuế</label><input value={editing.taxCode || ''} onChange={(e) => setEditing({ ...editing, taxCode: e.target.value })} /></div>
            <div className="field-group"><label>Người đại diện pháp luật</label><input value={editing.legalRepresentative || ''} onChange={(e) => setEditing({ ...editing, legalRepresentative: e.target.value })} /></div>
            <div className="field-group"><label>Mạng lưới / Chi nhánh</label><input value={editing.networkCode || ''} onChange={(e) => setEditing({ ...editing, networkCode: e.target.value })} /></div>
            <div className="field-group"><label>Địa chỉ</label><input value={editing.address || ''} onChange={(e) => setEditing({ ...editing, address: e.target.value })} /></div>
            <div className="field-group"><label>Hạn mức tháng (VNĐ)</label><input type="number" value={editing.monthlyBudgetLimitVnd} onChange={(e) => setEditing({ ...editing, monthlyBudgetLimitVnd: Number(e.target.value) })} /></div>
          </div>
        </CrudModal>
      )}
    </>
  );
}

export function WorkflowsPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/workflows?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/workflows/${editing.id}` : '/api/v1/masters/workflows';
      await apiFetch(url, { method: editing.id ? 'PUT' : 'POST', body: JSON.stringify(editing) });
      notify?.(true, 'Đã lưu Quy trình Phê duyệt Đa cấp.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  useVinaPageExport({
    title: 'Danh mục Quy trình Phê duyệt Đa cấp',
    onExportExcel: () => exportTableXlsx('Danh mục Quy trình Phê duyệt', 'QuyTrinhDuyet', ['Mã', 'Tên quy trình', 'Chế độ', 'Số bước', 'Biểu mẫu áp dụng', 'Chống tự duyệt', 'Trạng thái'], rows.map((r) => [r.code, r.name, r.routingMode, String(r.stepsCount), String(r.appliedFormsCount), r.allowSelfApproval ? 'Cho phép' : 'Cấm tự duyệt', r.isActive ? 'Hoạt động' : 'Ngưng']), 'quy-trinh-phe-duyet'),
    onExportPdf: () => exportTablePdf('DANH MỤC QUY TRÌNH PHÊ DUYỆT ĐA CẤP', 'Chuỗi cấp duyệt, SLA & kiểm soát Maker != Checker', ['Mã', 'Tên quy trình', 'Chế độ', 'Số bước', 'Biểu mẫu', 'Trạng thái'], rows.map((r) => [r.code, r.name, r.routingMode, String(r.stepsCount), String(r.appliedFormsCount), r.isActive ? 'Hoạt động' : 'Ngưng']), false, 'quy-trinh-phe-duyet')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Danh mục Quy trình Phê duyệt Đa cấp (Approval Workflow Definitions)"
        subtitle="Thiết kế chuỗi bước duyệt Cấp 1 → Cấp 2 → CFO, chống tự duyệt (Maker != Checker) & trả bổ sung"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa quy trình.'}
        onCreate={() => setEditing({
          code: '', name: '', routingMode: 'Sequential', allowSelfApproval: false, resumeFromReturnedStep: true, isActive: true,
          steps: [
            { stepNo: 1, stepName: 'Cấp 1: Trưởng bộ phận duyệt', approverType: 'DeptManager', approverTarget: 'sales@minisso.dev', approvalMode: 'AnyOne', slaHours: 8, allowReturnForFix: true },
            { stepNo: 2, stepName: 'Cấp 2: Kế toán trưởng / CFO', approverType: 'Role', approverTarget: 'ketoan@vinacore.vn', approvalMode: 'AnyOne', slaHours: 12, allowReturnForFix: true }
          ]
        })}
        columns={[{ label: 'Mã quy trình' }, { label: 'Tên quy trình & Các bước' }, { label: 'Định tuyến' }, { label: 'Kiểm soát' }, { label: 'Biểu mẫu dùng' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.code}</td>
            <td>
              <div style={{ fontWeight: 700 }}>{r.name}</div>
              <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', marginTop: 4 }}>
                {(r.steps || []).map((st) => (
                  <span key={st.stepNo} className="badge gray" style={{ fontSize: 10.5 }}>
                    B{st.stepNo}: {st.stepName} ({st.slaHours}h)
                  </span>
                ))}
              </div>
            </td>
            <td><span className="badge info">{r.routingMode}</span></td>
            <td>{r.allowSelfApproval ? <span className="badge warn">Cho tự duyệt</span> : <span className="badge ok">Cấm tự duyệt</span>}</td>
            <td className="tnum"><strong>{r.appliedFormsCount}</strong> biểu mẫu</td>
            <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r })}><Edit3 size={12} /> Sửa bước</button>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title={editing.id ? `Cấu hình Quy trình ${editing.code}` : 'Tạo Quy trình Phê duyệt Đa cấp'} onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã quy trình *</label><input value={editing.code} onChange={(e) => setEditing({ ...editing, code: e.target.value })} /></div>
            <div className="field-group"><label>Tên quy trình *</label><input value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} /></div>
            <div className="field-group">
              <label>Chế độ định tuyến</label>
              <select value={editing.routingMode} onChange={(e) => setEditing({ ...editing, routingMode: e.target.value })}>
                <option value="Sequential">Sequential (Tuần tự từng cấp)</option>
                <option value="Parallel">Parallel (Song song nhiều phòng)</option>
                <option value="RuleBased">RuleBased (Theo ngưỡng &amp; điểm)</option>
              </select>
            </div>
            <div className="field-group" style={{ justifyContent: 'center', paddingTop: 14 }}>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                <input type="checkbox" checked={editing.allowSelfApproval} onChange={(e) => setEditing({ ...editing, allowSelfApproval: e.target.checked })} />
                Cho phép tự duyệt
              </label>
            </div>
          </div>
          <div style={{ marginTop: 10 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 6 }}>
              <strong style={{ fontSize: 12.5 }}>Danh sách Bước duyệt ({(editing.steps || []).length})</strong>
              <button
                type="button" className="btn ghost xs"
                onClick={() => setEditing({ ...editing, steps: [...(editing.steps || []), { stepNo: (editing.steps?.length || 0) + 1, stepName: 'Bước duyệt mới', approverType: 'Role', approverTarget: '', slaHours: 12 }] })}
              >
                <Plus size={12} /> Thêm bước
              </button>
            </div>
            {(editing.steps || []).map((st, idx) => (
              <div key={idx} style={{ padding: 8, borderRadius: 8, border: '1px solid var(--border)', marginBottom: 6, background: 'var(--surface-subtle)' }}>
                <div style={{ display: 'grid', gridTemplateColumns: '1.6fr 1.2fr 0.6fr auto', gap: 6, alignItems: 'center' }}>
                  <input value={st.stepName} onChange={(e) => {
                    const copy = [...editing.steps]; copy[idx] = { ...st, stepName: e.target.value }; setEditing({ ...editing, steps: copy });
                  }} placeholder="Tên bước" />
                  <input value={st.approverTarget} onChange={(e) => {
                    const copy = [...editing.steps]; copy[idx] = { ...st, approverTarget: e.target.value }; setEditing({ ...editing, steps: copy });
                  }} placeholder="Email/Role duyệt" />
                  <input type="number" value={st.slaHours} onChange={(e) => {
                    const copy = [...editing.steps]; copy[idx] = { ...st, slaHours: Number(e.target.value) }; setEditing({ ...editing, steps: copy });
                  }} title="SLA (giờ)" />
                  <button type="button" className="btn danger xs" disabled={editing.steps.length <= 1} onClick={() => {
                    const copy = editing.steps.filter((_, i) => i !== idx).map((x, i) => ({ ...x, stepNo: i + 1 }));
                    setEditing({ ...editing, steps: copy });
                  }}><Trash2 size={12} /></button>
                </div>
              </div>
            ))}
          </div>
        </CrudModal>
      )}
    </>
  );
}

export function SlaPoliciesPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/sla-policies?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/sla-policies/${editing.id}` : '/api/v1/masters/sla-policies';
      await apiFetch(url, { method: editing.id ? 'PUT' : 'POST', body: JSON.stringify(editing) });
      notify?.(true, 'Đã lưu Chính sách SLA.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  useVinaPageExport({
    title: 'Danh mục Chính sách SLA & Leo thang Tự động',
    onExportExcel: () => exportTableXlsx('Danh mục Chính sách SLA', 'ChinhSachSLA', ['Mã SLA', 'Tên chính sách', 'Ưu tiên', 'Phản hồi (h)', 'Duyệt (h)', 'Cảnh báo %', 'Leo thang tới', 'Trạng thái'], rows.map((r) => [r.policyCode, r.name, r.priority, String(r.targetResponseHours), String(r.targetApprovalHours), `${r.warnAtPercent}%`, r.escalateToRole, r.isActive ? 'Hoạt động' : 'Ngưng']), 'chinh-sach-sla'),
    onExportPdf: () => exportTablePdf('DANH MỤC CHÍNH SÁCH SLA & LEO THANG', 'Cam kết thời gian xử lý hồ sơ theo mức độ ưu tiên', ['Mã SLA', 'Tên chính sách', 'Ưu tiên', 'Phản hồi', 'Hạn duyệt', 'Leo thang tới'], rows.map((r) => [r.policyCode, r.name, r.priority, `${r.targetResponseHours}h`, `${r.targetApprovalHours}h`, r.escalateToRole]), false, 'chinh-sach-sla')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Danh mục Chính sách SLA & Leo thang Tự động (SLA Policies)"
        subtitle="Ngưỡng phản hồi đầu tiên, hạn phê duyệt tối đa, cảnh báo 75% và leo thang 100%"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa thời hạn.'}
        onCreate={() => setEditing({ policyCode: '', name: '', priority: 'Normal', targetResponseHours: 4, targetApprovalHours: 24, warnAtPercent: 75, escalateAtPercent: 100, escalateToRole: 'SystemTenantAdmin', autoActionOnBreach: 'Escalate', isActive: true })}
        columns={[{ label: 'Mã SLA' }, { label: 'Tên chính sách' }, { label: 'Mức ưu tiên' }, { label: 'Phản hồi' }, { label: 'Hạn duyệt' }, { label: 'Leo thang tới' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.policyCode}</td>
            <td style={{ fontWeight: 600 }}>{r.name}</td>
            <td><span className={`badge ${r.priority === 'Critical' ? 'err' : r.priority === 'High' ? 'warn' : 'info'}`}>{r.priority}</span></td>
            <td className="tnum">{r.targetResponseHours} giờ</td>
            <td className="tnum"><strong>{r.targetApprovalHours} giờ</strong></td>
            <td className="mono">{r.escalateToRole} ({r.autoActionOnBreach})</td>
            <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r })}><Edit3 size={12} /> Sửa</button>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title={editing.id ? 'Cập nhật Chính sách SLA' : 'Thêm Chính sách SLA'} onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã SLA *</label><input value={editing.policyCode} onChange={(e) => setEditing({ ...editing, policyCode: e.target.value })} /></div>
            <div className="field-group"><label>Tên chính sách *</label><input value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} /></div>
            <div className="field-group">
              <label>Ưu tiên</label>
              <select value={editing.priority} onChange={(e) => setEditing({ ...editing, priority: e.target.value })}>
                <option value="Critical">Critical</option><option value="High">High</option><option value="Normal">Normal</option><option value="Low">Low</option>
              </select>
            </div>
            <div className="field-group"><label>Vai trò nhận leo thang</label><input value={editing.escalateToRole} onChange={(e) => setEditing({ ...editing, escalateToRole: e.target.value })} /></div>
            <div className="field-group"><label>Hạn phản hồi (giờ)</label><input type="number" value={editing.targetResponseHours} onChange={(e) => setEditing({ ...editing, targetResponseHours: Number(e.target.value) })} /></div>
            <div className="field-group"><label>Hạn phê duyệt (giờ)</label><input type="number" value={editing.targetApprovalHours} onChange={(e) => setEditing({ ...editing, targetApprovalHours: Number(e.target.value) })} /></div>
          </div>
        </CrudModal>
      )}
    </>
  );
}

export function OrganizationsPage({ notify, session }) {
  const canEdit = isAdmin(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/organizations?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/organizations/${editing.id}` : '/api/v1/masters/organizations';
      await apiFetch(url, { method: editing.id ? 'PUT' : 'POST', body: JSON.stringify(editing) });
      notify?.(true, 'Đã lưu thông tin Tổ chức.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  useVinaPageExport({
    title: 'Danh mục Tổ chức',
    onExportExcel: () => exportTableXlsx('Danh mục Tổ chức', 'ToChuc', ['Mã', 'Tên tổ chức', 'MST', 'Gói', 'Quota tháng', 'Biểu mẫu', 'Hồ sơ', 'Trạng thái'], rows.map((r) => [r.orgCode, r.name, r.taxCode || '', r.planTier, String(r.monthlySubQuota), String(r.activeFormsCount), String(r.submissionsCount), r.isActive ? 'Hoạt động' : 'Ngưng']), 'to-chuc-tenant'),
    onExportPdf: () => exportTablePdf('DANH MỤC TỔ CHỨC', 'Thông tin gói dịch vụ và sản lượng sử dụng', ['Mã', 'Tên tổ chức', 'MST', 'Gói', 'Quota tháng', 'Biểu mẫu', 'Hồ sơ', 'Trạng thái'], rows.map((r) => [r.orgCode, r.name, r.taxCode || 'Chưa cập nhật', r.planTier, String(r.monthlySubQuota), String(r.activeFormsCount), String(r.submissionsCount), r.isActive ? 'Hoạt động' : 'Ngưng']), false, 'to-chuc-tenant')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Danh mục Tổ chức"
        subtitle="Quản trị đơn vị sử dụng, mã số thuế, gói dịch vụ, hạn mức hồ sơ tháng và API Key đã che"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản trị viên được sửa tổ chức.'}
        onCreate={() => setEditing({ orgCode: '', name: '', taxCode: '', planTier: 'Enterprise', monthlySubQuota: 10000, isActive: true })}
        columns={[{ label: 'Mã Tổ chức' }, { label: 'Tên Tổ chức' }, { label: 'Mã số thuế' }, { label: 'Gói / Quota' }, { label: 'API Key' }, { label: 'Sử dụng' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.orgCode} {r.current && <span className="badge ok">Hiện tại</span>}</td>
            <td style={{ fontWeight: 600 }}>{r.name}</td>
            <td className="mono">{r.taxCode || <span className="muted">Chưa cập nhật</span>}</td>
            <td><span className="badge info">{r.planTier}</span> <span className="muted tnum">{r.monthlySubQuota.toLocaleString('vi-VN')}/tháng</span></td>
            <td className="mono muted">{r.apiKeyMasked}</td>
            <td className="tnum">{r.activeFormsCount} BM · {r.submissionsCount} HS</td>
            <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r })}><Edit3 size={12} /> Sửa</button>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title={editing.id ? 'Cập nhật Tổ chức' : 'Đăng ký Tổ chức mới'} onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã Tổ chức</label><input value={editing.orgCode} onChange={(e) => setEditing({ ...editing, orgCode: e.target.value })} /></div>
            <div className="field-group"><label>Tên Tổ chức *</label><input value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} /></div>
            <div className="field-group"><label>Mã số thuế</label><input value={editing.taxCode || ''} onChange={(e) => setEditing({ ...editing, taxCode: e.target.value })} /></div>
            <div className="field-group">
              <label>Gói dịch vụ</label>
              <select value={editing.planTier} onChange={(e) => setEditing({ ...editing, planTier: e.target.value })}>
                <option value="Enterprise">Enterprise</option><option value="Business">Business</option><option value="Standard">Standard</option>
              </select>
            </div>
            <div className="field-group"><label>Quota hồ sơ / tháng</label><input type="number" value={editing.monthlySubQuota} onChange={(e) => setEditing({ ...editing, monthlySubQuota: Number(e.target.value) })} /></div>
          </div>
        </CrudModal>
      )}
    </>
  );
}

export function LookupsPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [addingFor, setAddingFor] = useState(null);
  const [itemForm, setItemForm] = useState({ itemCode: '', label: '', extraValue: '' });

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/lookups?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const addItem = async () => {
    try {
      await apiFetch(`/api/v1/masters/lookups/${addingFor.code}/items`, { method: 'POST', body: JSON.stringify(itemForm) });
      notify?.(true, `Đã thêm mục vào từ điển ${addingFor.code}.`);
      setAddingFor(null);
      setItemForm({ itemCode: '', label: '', extraValue: '' });
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  useVinaPageExport({
    title: 'Từ điển Dữ liệu Dùng chung (Lookup)',
    onExportExcel: () => exportTableXlsx('Từ điển Dữ liệu Lookup', 'Lookup', ['Mã bảng', 'Tên bảng', 'Nguồn', 'Số mục', 'Chi tiết'], rows.map((r) => [r.code, r.name, r.sourceType, String((r.items || []).length), (r.items || []).map((i) => i.label).join(', ')]), 'tu-dien-du-lieu-lookup'),
    onExportPdf: () => exportTablePdf('TỪ ĐIỂN DỮ LIỆU DÙNG CHUNG', 'Danh mục chuẩn liên kết trường lookup_master', ['Mã bảng', 'Tên từ điển', 'Số mục', 'Các giá trị'], rows.map((r) => [r.code, r.name, String((r.items || []).length), (r.items || []).map((i) => i.label).join(', ')]), false, 'tu-dien-du-lieu-lookup')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Từ điển Dữ liệu Dùng chung (Lookup Datasets)"
        subtitle="Danh mục chuẩn hóa cho Showroom, Kho hàng, Trung tâm chi phí — liên kết động vào trường lookup_master"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa danh mục.'}
        columns={[{ label: 'Mã từ điển' }, { label: 'Tên từ điển' }, { label: 'Nguồn' }, { label: 'Các mục dữ liệu' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.code}</td>
            <td style={{ fontWeight: 600 }}>{r.name}</td>
            <td><span className="badge info">{r.sourceType}</span></td>
            <td>
              <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
                {(r.items || []).map((it) => (
                  <span key={it.id} className="badge gray">{it.itemCode}: {it.label}</span>
                ))}
              </div>
            </td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <button type="button" className="btn ghost xs" onClick={() => setAddingFor(r)}><Plus size={12} /> Thêm mục</button>}
            </td>
          </tr>
        )}
      />
      {addingFor && (
        <CrudModal title={`Thêm giá trị vào ${addingFor.code}`} onClose={() => setAddingFor(null)} onSave={addItem}>
          <div className="field-group"><label>Mã mục *</label><input value={itemForm.itemCode} onChange={(e) => setItemForm({ ...itemForm, itemCode: e.target.value })} /></div>
          <div className="field-group"><label>Nhãn hiển thị *</label><input value={itemForm.label} onChange={(e) => setItemForm({ ...itemForm, label: e.target.value })} /></div>
          <div className="field-group"><label>Giá trị phụ (Khu vực / Hạn mức)</label><input value={itemForm.extraValue} onChange={(e) => setItemForm({ ...itemForm, extraValue: e.target.value })} /></div>
        </CrudModal>
      )}
    </>
  );
}

export function DelegationsPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/delegations?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };
  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/delegations/${editing.id}` : '/api/v1/masters/delegations';
      await apiFetch(url, { method: editing.id ? 'PUT' : 'POST', body: JSON.stringify(editing) });
      notify?.(true, 'Đã lưu Ủy quyền Phê duyệt.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  useVinaPageExport({
    title: 'Danh mục Ủy quyền Phê duyệt',
    onExportExcel: () => exportTableXlsx('Danh mục Ủy quyền', 'UyQuyen', ['Mã', 'Người ủy quyền', 'Người nhận', 'Phạm vi', 'Trần hạn mức', 'Từ ngày', 'Đến ngày', 'Trạng thái'], rows.map((r) => [r.delegationCode, r.delegatorEmail, r.delegateeEmail, r.scope, String(r.maxLimitVnd), fmtDate(r.validFrom), fmtDate(r.validTo), r.status]), 'uy-quyen-phe-duyet'),
    onExportPdf: () => exportTablePdf('DANH MỤC ỦY QUYỀN PHÊ DUYỆT', 'Theo dõi thời hạn và trần phê duyệt ủy quyền', ['Mã', 'Người ủy quyền', 'Người nhận', 'Trần VNĐ', 'Hiệu lực đến', 'Trạng thái'], rows.map((r) => [r.delegationCode, r.delegatorEmail, r.delegateeEmail, fmtVnd(r.maxLimitVnd), fmtDate(r.validTo), r.status]), false, 'uy-quyen-phe-duyet')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Danh mục Ủy quyền Phê duyệt (Approval Delegations)"
        subtitle="Ủy quyền duyệt hồ sơ tạm thời khi nghỉ phép/công tác kèm trần hạn mức"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        onCreate={() => setEditing({ delegationCode: '', delegatorEmail: canEdit ? '' : session?.email || '', delegateeEmail: '', scope: 'All', maxLimitVnd: 50000000, validFrom: new Date().toISOString().slice(0, 16), validTo: new Date(Date.now() + 7 * 86400000).toISOString().slice(0, 16), reason: '', status: 'Active' })}
        columns={[{ label: 'Mã UQ' }, { label: 'Người ủy quyền' }, { label: 'Người nhận ủy quyền' }, { label: 'Trần hạn mức' }, { label: 'Hiệu lực' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700 }}>{r.delegationCode}</td>
            <td className="mono">{r.delegatorEmail}</td>
            <td className="mono">{r.delegateeEmail}</td>
            <td className="tnum">{fmtVnd(r.maxLimitVnd)}</td>
            <td className="muted" style={{ fontSize: 12 }}>{fmtDate(r.validFrom)} → {fmtDate(r.validTo)}</td>
            <td><StatusBadge status={r.status} /></td>
            <td style={{ textAlign: 'right' }}>
              {(canEdit || isMe(session, r.delegatorEmail)) && <button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r })}><Edit3 size={12} /> Sửa</button>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title="Thông tin Ủy quyền Phê duyệt" onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Email người ủy quyền *</label><input readOnly={!canEdit} title={canEdit ? undefined : 'Bạn chỉ ủy quyền được việc của chính mình'} value={editing.delegatorEmail} onChange={(e) => setEditing({ ...editing, delegatorEmail: e.target.value })} /></div>
            <div className="field-group"><label>Email người nhận *</label><input value={editing.delegateeEmail} onChange={(e) => setEditing({ ...editing, delegateeEmail: e.target.value })} /></div>
            <div className="field-group"><label>Trần hạn mức (VNĐ)</label><input type="number" value={editing.maxLimitVnd} onChange={(e) => setEditing({ ...editing, maxLimitVnd: Number(e.target.value) })} /></div>
            <div className="field-group">
              <label>Trạng thái</label>
              <select value={editing.status} onChange={(e) => setEditing({ ...editing, status: e.target.value })}>
                <option value="Active">Đang hoạt động</option><option value="Scheduled">Đã lên lịch</option><option value="Revoked">Đã thu hồi</option>
              </select>
            </div>
          </div>
          <div className="field-group"><label>Lý do ủy quyền</label><input value={editing.reason || ''} onChange={(e) => setEditing({ ...editing, reason: e.target.value })} /></div>
        </CrudModal>
      )}
    </>
  );
}

export function AuthorityMatrixPage({ notify, session }) {
  const canEdit = isManager(session);
  const [rows, setRows] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [workflows, setWorkflows] = useState([]);
  const [orgUnits, setOrgUnits] = useState([]);
  const [editing, setEditing] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      const res = await apiFetch(`/api/v1/masters/authority-matrix?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
      setRows(res.items || []);
      setTotalCount(res.totalCount || 0);
    } catch (e) { notify?.(false, e.message); }
  };

  useEffect(() => {
    Promise.all([
      apiFetch('/api/v1/masters/workflows?pageSize=100').catch(() => ({ items: [] })),
      apiFetch('/api/v1/masters/org-units?pageSize=100').catch(() => ({ items: [] }))
    ]).then(([w, u]) => { setWorkflows(w.items || []); setOrgUnits(u.items || []); });
  }, []);

  useEffect(() => { load(); }, [q, page, pageSize]);

  const save = async () => {
    setSaving(true);
    try {
      const url = editing.id ? `/api/v1/masters/authority-matrix/${editing.id}` : '/api/v1/masters/authority-matrix';
      await apiFetch(url, {
        method: editing.id ? 'PUT' : 'POST',
        body: JSON.stringify({
          ...editing,
          orgUnitId: editing.orgUnitId ? Number(editing.orgUnitId) : null,
          workflowId: editing.workflowId ? Number(editing.workflowId) : null,
          minAmount: Number(editing.minAmount || 0),
          maxAmount: Number(editing.maxAmount || 0)
        })
      });
      notify?.(true, 'Đã lưu quy tắc Ma trận thẩm quyền.');
      setEditing(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  const remove = async (id) => {
    try {
      await apiFetch(`/api/v1/masters/authority-matrix/${id}`, { method: 'DELETE' });
      notify?.(true, 'Đã xóa quy tắc thẩm quyền.');
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  useVinaPageExport({
    title: 'Ma trận Thẩm quyền Tài chính',
    onExportExcel: () => exportTableXlsx('Ma trận Thẩm quyền Tài chính', 'ThamQuyen', ['Mã rule', 'Phạm vi', 'Đơn vị', 'Từ mức', 'Đến mức', 'Vai trò duyệt', 'Quy trình định tuyến', 'Kiểm soát kép', 'Trạng thái'], rows.map((r) => [r.ruleCode, r.scopeType, r.orgUnitName, String(r.minAmount), String(r.maxAmount), r.requiredRole, r.workflowName, r.requireDualSign ? 'Bắt buộc 2 chữ ký' : '1 chữ ký', r.isActive ? 'Hoạt động' : 'Ngưng']), 'ma-tran-tham-quyen'),
    onExportPdf: () => exportTablePdf('MA TRẬN THẨM QUYỀN PHÊ DUYỆT', 'Định tuyến quy trình tự động theo hạn mức ngân sách', ['Mã', 'Phạm vi', 'Đơn vị', 'Ngưỡng (VNĐ)', 'Quy trình', 'Kiểm soát kép'], rows.map((r) => [r.ruleCode, r.scopeType, r.orgUnitName, `${fmtVnd(r.minAmount)} - ${r.maxAmount > 0 ? fmtVnd(r.maxAmount) : 'Không giới hạn'}`, r.workflowName, r.requireDualSign ? 'Dual-Sign' : 'Standard']), true, 'ma-tran-tham-quyen')
  }, [rows]);

  return (
    <>
      <MasterDataGrid
        title="Ma trận Thẩm quyền Tài chính & Định tuyến Tự động (Authority Matrix)"
        subtitle="Tự động chọn Quy trình phê duyệt & yêu cầu Kiểm soát kép (Dual Sign) theo ngưỡng tiền và đơn vị"
        q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
        page={page} pageSize={pageSize} totalCount={totalCount} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
        lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa thẩm quyền.'}
        onCreate={() => setEditing({ ruleCode: '', scopeType: 'Expense', orgUnitId: '', currencyCode: 'VND', minAmount: 10000000, maxAmount: 100000000, requiredRole: 'CFO', workflowId: workflows[0]?.id || '', requireDualSign: true, isActive: true })}
        columns={[{ label: 'Mã quy tắc' }, { label: 'Phạm vi & Đơn vị' }, { label: 'Khoảng hạn mức' }, { label: 'Vai trò duyệt' }, { label: 'Quy trình định tuyến' }, { label: 'Kiểm soát kép' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
        rows={rows}
        renderRow={(r) => (
          <tr key={r.id}>
            <td className="mono" style={{ fontWeight: 700, color: 'var(--brand)' }}>{r.ruleCode}</td>
            <td><span className="badge info">{r.scopeType}</span><div className="muted" style={{ fontSize: 11.5 }}>{r.orgUnitName}</div></td>
            <td className="tnum">{fmtVnd(r.minAmount)} → {r.maxAmount > 0 ? fmtVnd(r.maxAmount) : 'Không trần'}</td>
            <td className="mono">{r.requiredRole}</td>
            <td><strong>{r.workflowName}</strong></td>
            <td>{r.requireDualSign ? <span className="badge warn">Dual-Sign</span> : <span className="badge gray">Chuẩn</span>}</td>
            <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
            <td style={{ textAlign: 'right' }}>
              {canEdit && <><button type="button" className="btn ghost xs" onClick={() => setEditing({ ...r, orgUnitId: r.orgUnitId || '', workflowId: r.workflowId || '' })}><Edit3 size={12} /> Sửa</button>{' '}
              <button type="button" className="btn ghost xs" onClick={() => remove(r.id)}><Trash2 size={12} /></button></>}
            </td>
          </tr>
        )}
      />
      {editing && (
        <CrudModal title={editing.id ? `Sửa Quy tắc ${editing.ruleCode}` : 'Thêm Quy tắc Thẩm quyền'} onClose={() => setEditing(null)} onSave={save} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã quy tắc *</label><input value={editing.ruleCode} onChange={(e) => setEditing({ ...editing, ruleCode: e.target.value })} placeholder="AUTH-20M-100M" /></div>
            <div className="field-group"><label>Phạm vi</label><select value={editing.scopeType} onChange={(e) => setEditing({ ...editing, scopeType: e.target.value })}><option value="Expense">Expense (Chi phí)</option><option value="Discount">Discount (Chiết khấu)</option><option value="Import1688">Import1688</option><option value="B2B">B2B</option></select></div>
            <div className="field-group"><label>Mức tối thiểu (VNĐ)</label><input type="number" value={editing.minAmount} onChange={(e) => setEditing({ ...editing, minAmount: e.target.value })} /></div>
            <div className="field-group"><label>Mức tối đa (0 = Không giới hạn)</label><input type="number" value={editing.maxAmount} onChange={(e) => setEditing({ ...editing, maxAmount: e.target.value })} /></div>
            <div className="field-group"><label>Vai trò bắt buộc</label><input value={editing.requiredRole} onChange={(e) => setEditing({ ...editing, requiredRole: e.target.value })} /></div>
            <div className="field-group"><label>Đơn vị áp dụng</label><select value={editing.orgUnitId} onChange={(e) => setEditing({ ...editing, orgUnitId: e.target.value })}><option value="">Toàn công ty</option>{orgUnits.map((u) => <option key={u.id} value={u.id}>{u.unitName}</option>)}</select></div>
            <div className="field-group"><label>Định tuyến sang Quy trình</label><select value={editing.workflowId} onChange={(e) => setEditing({ ...editing, workflowId: e.target.value })}><option value="">Mặc định biểu mẫu</option>{workflows.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</select></div>
            <div className="field-group" style={{ justifyContent: 'center', paddingTop: 14 }}>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                <input type="checkbox" checked={Boolean(editing.requireDualSign)} onChange={(e) => setEditing({ ...editing, requireDualSign: e.target.checked })} />
                Bắt buộc Kiểm soát kép (Dual Sign)
              </label>
            </div>
          </div>
        </CrudModal>
      )}
    </>
  );
}

export function WebhooksRolesPage({ notify, session }) {
  const canEdit = isManager(session);
  const [tab, setTab] = useState('webhooks');
  const [hooks, setHooks] = useState([]);
  const [hookTotal, setHookTotal] = useState(0);
  const [roles, setRoles] = useState([]);
  const [roleTotal, setRoleTotal] = useState(0);
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(15);
  const [editingHook, setEditingHook] = useState(null);
  const [editingRole, setEditingRole] = useState(null);
  const [saving, setSaving] = useState(false);

  const load = async () => {
    try {
      if (tab === 'webhooks') {
        const res = await apiFetch(`/api/v1/masters/webhooks?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
        setHooks(res.items || []); setHookTotal(res.totalCount || 0);
      } else {
        const res = await apiFetch(`/api/v1/masters/member-roles?q=${encodeURIComponent(q)}&page=${page}&pageSize=${pageSize}`);
        setRoles(res.items || []); setRoleTotal(res.totalCount || 0);
      }
    } catch (e) { notify?.(false, e.message); }
  };

  useEffect(() => { load(); }, [tab, q, page, pageSize]);

  const pingHook = async (id) => {
    try {
      const res = await apiFetch(`/api/v1/masters/webhooks/${id}/test`, { method: 'POST' });
      notify?.(true, res.message || 'Đã ping webhook thành công.');
      load();
    } catch (e) { notify?.(false, e.message); }
  };

  const saveHook = async () => {
    setSaving(true);
    try {
      const url = editingHook.id ? `/api/v1/masters/webhooks/${editingHook.id}` : '/api/v1/masters/webhooks';
      await apiFetch(url, { method: editingHook.id ? 'PUT' : 'POST', body: JSON.stringify({ ...editingHook, timeoutMs: Number(editingHook.timeoutMs || 5000) }) });
      notify?.(true, 'Đã lưu cấu hình Webhook.');
      setEditingHook(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  const saveRole = async () => {
    setSaving(true);
    try {
      const url = editingRole.id ? `/api/v1/masters/member-roles/${editingRole.id}` : '/api/v1/masters/member-roles';
      await apiFetch(url, { method: editingRole.id ? 'PUT' : 'POST', body: JSON.stringify({ ...editingRole, maxApprovalLimitVnd: Number(editingRole.maxApprovalLimitVnd || 0) }) });
      notify?.(true, 'Đã lưu phân quyền RBAC.');
      setEditingRole(null);
      load();
    } catch (e) { notify?.(false, e.message); } finally { setSaving(false); }
  };

  useVinaPageExport({
    title: tab === 'webhooks' ? 'Cấu hình Webhook Liên hệ thống' : 'Phân quyền Thành viên & Hạn mức Duyệt (RBAC)',
    onExportExcel: () =>
      tab === 'webhooks'
        ? exportTableXlsx('Danh mục Webhook MiniForm', 'Webhooks', ['Mã', 'Hệ thống đích', 'URL', 'Sự kiện', 'Tỷ lệ thành công', 'Lần gọi cuối', 'Trạng thái'], hooks.map((h) => [h.endpointCode, h.targetApp, h.targetUrl, h.subscribedEvents, `${h.successRatePct}%`, fmtDate(h.lastTriggeredAt), h.isActive ? 'Hoạt động' : 'Tắt']), 'webhook-lien-he-thong')
        : exportTableXlsx('Danh mục Phân quyền Thành viên', 'RBAC', ['Email', 'Họ tên', 'Phòng ban', 'Vai trò', 'Hạn mức duyệt VNĐ', 'Trạng thái'], roles.map((r) => [r.userEmail, r.displayName, r.orgUnitName, r.roleName, String(r.maxApprovalLimitVnd), r.isActive ? 'Hoạt động' : 'Khóa']), 'phan-quyen-thanh-vien-rbac'),
    onExportPdf: () =>
      tab === 'webhooks'
        ? exportTablePdf('DANH MỤC WEBHOOK LIÊN HỆ THỐNG', 'Giám sát tích hợp sự kiện MiniForm', ['Mã', 'Ứng dụng', 'Sự kiện', 'Tỷ lệ %', 'Lần cuối'], hooks.map((h) => [h.endpointCode, h.targetApp, h.subscribedEvents, `${h.successRatePct}%`, fmtDate(h.lastTriggeredAt)]), false, 'webhook-lien-he-thong')
        : exportTablePdf('DANH MỤC PHÂN QUYỀN & HẠN MỨC DUYỆT', 'Kiểm soát vai trò phê duyệt nội bộ', ['Email', 'Họ tên', 'Phòng ban', 'Vai trò', 'Hạn mức VNĐ'], roles.map((r) => [r.userEmail, r.displayName, r.orgUnitName, r.roleName, fmtVnd(r.maxApprovalLimitVnd)]), false, 'phan-quyen-thanh-vien-rbac')
  }, [tab, hooks, roles]);

  return (
    <>
      <div className="mf-tabs">
        <button type="button" className={`mf-tab ${tab === 'webhooks' ? 'active' : ''}`} onClick={() => { setTab('webhooks'); setPage(1); }}>Tích hợp Webhook Liên hệ thống</button>
        <button type="button" className={`mf-tab ${tab === 'roles' ? 'active' : ''}`} onClick={() => { setTab('roles'); setPage(1); }}>Thành viên &amp; Vai trò Duyệt (RBAC)</button>
      </div>

      {tab === 'webhooks' ? (
        <MasterDataGrid
          title="Cấu hình Webhook Kết nối Hệ sinh thái"
          subtitle="Đẩy sự kiện submission.approved, submission.voided sang MiniHR, QinvoiceLite, DropshipOpsVN"
          q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
          page={page} pageSize={pageSize} totalCount={hookTotal} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
          lockReason={isAdmin(session) ? '' : 'Chỉ xem. Quản trị viên được sửa webhook.'}
          onCreate={() => setEditingHook({ endpointCode: '', targetApp: 'MiniHR', targetUrl: '', subscribedEvents: 'submission.approved,submission.voided', timeoutMs: 5000, isActive: true })}
          columns={[{ label: 'Mã Endpoint' }, { label: 'Ứng dụng đích' }, { label: 'Target URL & Sự kiện' }, { label: 'Tỷ lệ thành công' }, { label: 'Lần gọi cuối' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
          rows={hooks}
          renderRow={(r) => (
            <tr key={r.id}>
              <td className="mono" style={{ fontWeight: 700 }}>{r.endpointCode}</td>
              <td><span className="badge info">{r.targetApp}</span></td>
              <td><div className="mono" style={{ fontSize: 11.5 }}>{r.targetUrl}</div><div className="muted" style={{ fontSize: 11 }}>{r.subscribedEvents}</div></td>
              <td className="tnum" style={{ fontWeight: 700, color: 'var(--ok)' }}>{r.successRatePct}%</td>
              <td className="muted tnum" style={{ fontSize: 12 }}>{fmtDate(r.lastTriggeredAt)}</td>
              <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
              <td style={{ textAlign: 'right' }}>
                {isAdmin(session) && <div style={{ display: 'inline-flex', gap: 5 }}>
                  <button type="button" className="btn ghost xs" onClick={() => pingHook(r.id)}>Ping thử</button>
                  <button type="button" className="btn ghost xs" onClick={() => setEditingHook({ ...r })}><Edit3 size={12} /> Sửa</button>
                </div>}
              </td>
            </tr>
          )}
        />
      ) : (
        <MasterDataGrid
          title="Phân quyền Thành viên & Hạn mức Duyệt (RBAC)"
          subtitle="Quản lý vai trò Quản trị hệ thống, Người duyệt phòng ban, Kiểm soát tài chính & hạn mức duyệt VNĐ"
          q={q} onSearchChange={(v) => { setQ(v); setPage(1); }}
          page={page} pageSize={pageSize} totalCount={roleTotal} onPageChange={setPage} onPageSizeChange={(s) => { setPageSize(s); setPage(1); }}
          lockReason={canEdit ? '' : 'Chỉ xem. Quản lý trở lên được sửa phân quyền.'}
          onCreate={() => setEditingRole({ userEmail: '', displayName: '', roleName: 'DepartmentApprover', maxApprovalLimitVnd: 50000000, isActive: true })}
          columns={[{ label: 'Email SSO' }, { label: 'Họ và tên' }, { label: 'Phòng ban' }, { label: 'Vai trò RBAC' }, { label: 'Hạn mức tối đa', align: 'right' }, { label: 'Trạng thái' }, { label: 'Thao tác', align: 'right' }]}
          rows={roles}
          renderRow={(r) => (
            <tr key={r.id}>
              <td className="mono" style={{ fontWeight: 700 }}>{r.userEmail}</td>
              <td><strong>{r.displayName}</strong></td>
              <td>{r.orgUnitName}</td>
              <td><span className="badge info">{r.roleName}</span></td>
              <td className="tnum" style={{ textAlign: 'right', fontWeight: 700 }}>{fmtVnd(r.maxApprovalLimitVnd)}</td>
              <td><StatusBadge status={r.isActive ? 'Active' : 'Closed'} /></td>
              <td style={{ textAlign: 'right' }}>
                {canEdit && (isAdmin(session) || !isMe(session, r.userEmail)
                  ? <button type="button" className="btn ghost xs" onClick={() => setEditingRole({ ...r })}><Edit3 size={12} /> Sửa</button>
                  : <span className="muted">Nhờ quản trị viên</span>)}
              </td>
            </tr>
          )}
        />
      )}

      {editingHook && (
        <CrudModal title="Thông tin Webhook Tích hợp" onClose={() => setEditingHook(null)} onSave={saveHook} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Mã Webhook *</label><input value={editingHook.endpointCode} onChange={(e) => setEditingHook({ ...editingHook, endpointCode: e.target.value })} /></div>
            <div className="field-group"><label>Ứng dụng đích</label><input value={editingHook.targetApp} onChange={(e) => setEditingHook({ ...editingHook, targetApp: e.target.value })} /></div>
            <div className="field-group"><label>Timeout (ms)</label><input type="number" value={editingHook.timeoutMs} onChange={(e) => setEditingHook({ ...editingHook, timeoutMs: e.target.value })} /></div>
            <div className="field-group"><label>Sự kiện đăng ký</label><input value={editingHook.subscribedEvents} onChange={(e) => setEditingHook({ ...editingHook, subscribedEvents: e.target.value })} /></div>
          </div>
          <div className="field-group"><label>Target URL *</label><input value={editingHook.targetUrl} onChange={(e) => setEditingHook({ ...editingHook, targetUrl: e.target.value })} /></div>
        </CrudModal>
      )}

      {editingRole && (
        <CrudModal title="Phân quyền Thành viên RBAC" onClose={() => setEditingRole(null)} onSave={saveRole} saving={saving}>
          <div className="form-grid">
            <div className="field-group"><label>Email SSO *</label><input value={editingRole.userEmail} onChange={(e) => setEditingRole({ ...editingRole, userEmail: e.target.value })} /></div>
            <div className="field-group"><label>Họ và tên *</label><input value={editingRole.displayName} onChange={(e) => setEditingRole({ ...editingRole, displayName: e.target.value })} /></div>
            <div className="field-group"><label>Vai trò</label><select value={editingRole.roleName} onChange={(e) => setEditingRole({ ...editingRole, roleName: e.target.value })}><RoleOptions /></select></div>
            <div className="field-group"><label>Hạn mức duyệt tối đa (VNĐ)</label><input type="number" value={editingRole.maxApprovalLimitVnd} onChange={(e) => setEditingRole({ ...editingRole, maxApprovalLimitVnd: e.target.value })} /></div>
          </div>
        </CrudModal>
      )}
    </>
  );
}
