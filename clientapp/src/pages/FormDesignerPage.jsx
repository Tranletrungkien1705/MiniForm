import React, { useEffect, useState } from 'react';
import { FormInlineBusy } from '../components/suiteMotion.jsx';
import { useNavigate, useParams } from 'react-router-dom';
import { Plus, Trash2, ArrowUp, ArrowDown, Save, CheckCircle, Eye, GripVertical, ShieldCheck } from 'lucide-react';
import { apiFetch, exportTablePdf, exportTableXlsx, isManager } from '../api';
import DynamicFormRenderer from '../components/DynamicFormRenderer';
import { useVinaPageExport } from '../vinacore-ui';

const FIELD_TYPES = [
  { value: 'text', label: 'Văn bản ngắn (text)' },
  { value: 'textarea', label: 'Đoạn văn bản (textarea)' },
  { value: 'number', label: 'Số (number)' },
  { value: 'currency', label: 'Tiền tệ VNĐ (currency)' },
  { value: 'date', label: 'Ngày (date)' },
  { value: 'datetime', label: 'Ngày giờ (datetime)' },
  { value: 'select', label: 'Danh sách chọn (select)' },
  { value: 'radio', label: 'Chọn một (radio)' },
  { value: 'checkbox', label: 'Ô tích chọn (checkbox)' },
  { value: 'file', label: 'Đính kèm chứng từ (file)' },
  { value: 'signature', label: 'Chữ ký điện tử (signature)' },
  { value: 'lookup_master', label: 'Tra cứu Master (lookup_master)' },
  { value: 'computed', label: 'Trường tự tính (computed)' },
  { value: 'repeater_table', label: 'Bảng dòng lặp (repeater_table)' }
];

const DEFAULT_REPEATER_COLS = 'item:Hạng mục:text, qty:Số lượng:number, unitPrice:Đơn giá:number';

const emptyField = (type = 'text', label = 'Trường thông tin mới') => ({
  name: '',
  label,
  type,
  required: true,
  optionsText: '',
  columnsText: type === 'repeater_table' ? DEFAULT_REPEATER_COLS : '',
  placeholder: '',
  pattern: '',
  errorMessage: '',
  min: '',
  max: '',
  lookupCode: 'DEALER_BRANCH',
  formula: '',
  isPii: false,
  condField: '',
  condOp: 'eq',
  condValue: '',
  condTarget: 'none' // none | visibleWhen | requiredWhen
});

function toBuilderField(f) {
  const condTarget = f.visibleWhen ? 'visibleWhen' : f.requiredWhen ? 'requiredWhen' : 'none';
  const cond = f.visibleWhen || f.requiredWhen || {};
  return {
    name: f.name || '',
    label: f.label || '',
    type: f.type || 'text',
    required: Boolean(f.required),
    optionsText: Array.isArray(f.options) ? f.options.join(', ') : '',
    columnsText: Array.isArray(f.columns) ? f.columns.map((c) => `${c.name}:${c.label}:${c.type || 'text'}`).join(', ') : '',
    placeholder: f.placeholder || '',
    pattern: f.pattern || '',
    errorMessage: f.errorMessage || '',
    min: f.min ?? '',
    max: f.max ?? '',
    lookupCode: f.lookupCode || 'DEALER_BRANCH',
    formula: f.formula || '',
    isPii: Boolean(f.isPii),
    condField: cond.field || '',
    condOp: cond.op || 'eq',
    condValue: cond.value || '',
    condTarget
  };
}

function toApiField(f) {
  const options = ['select', 'radio'].includes(f.type)
    ? f.optionsText.split(',').map((s) => s.trim()).filter(Boolean)
    : null;
  const columns = f.type === 'repeater_table'
    ? (f.columnsText || DEFAULT_REPEATER_COLS).split(',').map((part, idx) => {
      const [cName, cLabel, cType] = part.split(':').map((x) => x.trim());
      return { name: cName || `col_${idx + 1}`, label: cLabel || cName || `Cột ${idx + 1}`, type: cType === 'number' ? 'number' : 'text' };
    }).filter((c) => c.name)
    : null;
  const condObj = f.condTarget !== 'none' && f.condField.trim()
    ? { field: f.condField.trim(), op: f.condOp || 'eq', value: f.condValue }
    : null;
  return {
    name: f.name.trim() || undefined,
    label: f.label.trim(),
    type: f.type,
    required: Boolean(f.required),
    options,
    columns,
    placeholder: f.placeholder.trim() || null,
    pattern: f.pattern.trim() || null,
    errorMessage: f.errorMessage.trim() || null,
    min: f.min === '' || f.min === null ? null : Number(f.min),
    max: f.max === '' || f.max === null ? null : Number(f.max),
    lookupCode: f.type === 'lookup_master' ? f.lookupCode : null,
    formula: f.type === 'computed' ? f.formula.trim() : null,
    isPii: Boolean(f.isPii),
    visibleWhen: f.condTarget === 'visibleWhen' ? condObj : null,
    requiredWhen: f.condTarget === 'requiredWhen' ? condObj : null
  };
}

const createDefaultCode = () => 'FORM-NEW-' + Math.floor(100 + Math.random() * 900);

const createDefaultFields = () => [
  { ...emptyField(), name: 'fullName', label: 'Họ và tên', type: 'text', required: true, isPii: true },
  { ...emptyField(), name: 'amount', label: 'Số tiền đề xuất (VNĐ)', type: 'currency', required: true, min: 0 }
];

export default function FormDesignerPage({ notify, session }) {
  const { id } = useParams();
  const isEdit = Boolean(id);
  const workflowLocked = isEdit && !isManager(session); // máy chủ từ chối nhân viên đổi quy trình của biểu mẫu đã có
  const navigate = useNavigate();

  const [code, setCode] = useState(createDefaultCode);
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [category, setCategory] = useState('Nghiệp vụ');
  const [publicSlug, setPublicSlug] = useState('');
  const [defaultWorkflowId, setDefaultWorkflowId] = useState('');
  const [orgUnitId, setOrgUnitId] = useState('');
  const [categoryId, setCategoryId] = useState(null);
  const [requirePiiConsent, setRequirePiiConsent] = useState(true);
  const [changeSummary, setChangeSummary] = useState('');
  const [fields, setFields] = useState(createDefaultFields);

  const [categories, setCategories] = useState([]);
  const [workflows, setWorkflows] = useState([]);
  const [orgUnits, setOrgUnits] = useState([]);
  const [validationRules, setValidationRules] = useState([]);
  const [dragIdx, setDragIdx] = useState(null);
  const [previewValues, setPreviewValues] = useState({});
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    Promise.all([
      apiFetch('/api/v1/masters/categories?pageSize=100').catch(() => ({ items: [] })),
      apiFetch('/api/v1/masters/workflows?pageSize=100').catch(() => ({ items: [] })),
      apiFetch('/api/v1/masters/org-units?pageSize=100').catch(() => ({ items: [] }))
    ]).then(([c, w, u]) => {
      setCategories(c.items || []);
      setWorkflows(w.items || []);
      setOrgUnits(u.items || []);
    });
  }, []);

  useEffect(() => {
    if (!id) {
      setCode(createDefaultCode());
      setTitle('');
      setDescription('');
      setCategory('Nghiệp vụ');
      setPublicSlug('');
      setDefaultWorkflowId('');
      setOrgUnitId('');
      setCategoryId(null);
      setRequirePiiConsent(true);
      setChangeSummary('');
      setFields(createDefaultFields());
      setValidationRules([]);
      setPreviewValues({});
      setDragIdx(null);
      return;
    }
    let cancelled = false;
    apiFetch(`/api/forms/${id}`)
      .then((f) => {
        if (cancelled) return;
        setCode(f.code || '');
        setTitle(f.title || '');
        setDescription(f.description || '');
        setCategory(f.category || 'Nghiệp vụ');
        setPublicSlug(f.publicSlug || '');
        setDefaultWorkflowId(f.defaultWorkflowId ? String(f.defaultWorkflowId) : '');
        setOrgUnitId(f.orgUnitId ? String(f.orgUnitId) : '');
        setCategoryId(f.categoryId ?? null);
        setRequirePiiConsent(f.requirePiiConsent ?? true);
        setChangeSummary('');
        setFields((f.fields || []).map(toBuilderField));
        setValidationRules(f.validationRules || []);
        setPreviewValues({});
        setDragIdx(null);
      })
      .catch((e) => { if (!cancelled) notify?.(false, e.message); });
    return () => { cancelled = true; };
  }, [id]);

  const updateField = (idx, patch) => {
    setFields((prev) => prev.map((f, i) => (i === idx ? { ...f, ...patch } : f)));
  };

  const moveField = (idx, dir) => {
    const next = idx + dir;
    if (next < 0 || next >= fields.length) return;
    setFields((prev) => {
      const copy = [...prev];
      const [item] = copy.splice(idx, 1);
      copy.splice(next, 0, item);
      return copy;
    });
  };

  const handleDropReorder = (targetIdx) => {
    if (dragIdx === null || dragIdx === targetIdx) { setDragIdx(null); return; }
    setFields((prev) => {
      const copy = [...prev];
      const [moved] = copy.splice(dragIdx, 1);
      copy.splice(targetIdx, 0, moved);
      return copy;
    });
    setDragIdx(null);
  };

  const saveForm = async (publishAfter = false) => {
    if (!title.trim() || (!isEdit && !code.trim())) {
      notify?.(false, 'Vui lòng nhập đầy đủ Mã và Tiêu đề biểu mẫu.');
      return;
    }
    if (fields.length === 0) {
      notify?.(false, 'Biểu mẫu cần tối thiểu 1 trường dữ liệu.');
      return;
    }
    setSaving(true);
    try {
      const apiFields = fields.map(toApiField);
      let savedId = id;
      if (isEdit) {
        const res = await apiFetch(`/api/forms/${id}`, {
          method: 'PUT',
          body: JSON.stringify({
            title,
            description,
            category,
            categoryId,
            fields: apiFields,
            orgUnitId: orgUnitId ? Number(orgUnitId) : null,
            defaultWorkflowId: defaultWorkflowId ? Number(defaultWorkflowId) : null,
            requirePiiConsent,
            changeSummary,
            validationRules
          })
        });
        savedId = res.id;
        notify?.(true, `Đã cập nhật ${res.code} (Phiên bản v${res.version}).`);
      } else {
        const res = await apiFetch('/api/forms', {
          method: 'POST',
          body: JSON.stringify({
            code,
            title,
            description,
            category,
            categoryId,
            publicSlug: publicSlug || null,
            fields: apiFields,
            orgUnitId: orgUnitId ? Number(orgUnitId) : null,
            defaultWorkflowId: defaultWorkflowId ? Number(defaultWorkflowId) : null,
            requirePiiConsent,
            validationRules
          })
        });
        savedId = res.id;
        notify?.(true, `Đã tạo biểu mẫu mới ${res.code}.`);
      }
      if (publishAfter && savedId) {
        await apiFetch(`/api/forms/${savedId}/publish`, { method: 'POST' });
        notify?.(true, 'Đã phát hành biểu mẫu công khai.');
      }
      navigate('/forms');
    } catch (e) {
      notify?.(false, e.message);
    } finally {
      setSaving(false);
    }
  };

  const previewFields = fields.map(toApiField).map((f, i) => ({ ...f, name: f.name || `field_${i}` }));

  useVinaPageExport({
    title: `Thiết kế Biểu mẫu: ${title || code}`,
    onExportExcel: () => exportTableXlsx(
      `Cấu trúc Trường Biểu mẫu ${code}`,
      'CauTrucBieuMau',
      ['STT', 'Khóa trường', 'Nhãn hiển thị', 'Kiểu dữ liệu', 'Bắt buộc', 'PII', 'Điều kiện / Công thức'],
      fields.map((f, i) => [
        String(i + 1), f.name || `field_${i + 1}`, f.label, f.type,
        f.required ? 'Có' : 'Không', f.isPii ? 'PII' : 'Thường',
        f.condTarget !== 'none' ? `${f.condTarget}: ${f.condField} ${f.condOp} ${f.condValue}` : (f.formula || '—')
      ]),
      `thiet-ke-bieu-mau-${code}`
    ),
    onExportPdf: () => exportTablePdf(
      `CẤU TRÚC THIẾT KẾ BIỂU MẪU: ${code}`,
      title || 'Biểu mẫu động chưa đặt tiêu đề',
      ['STT', 'Khóa trường', 'Nhãn hiển thị', 'Kiểu', 'Bắt buộc', 'PII'],
      fields.map((f, i) => [
        String(i + 1), f.name || `field_${i + 1}`, f.label, f.type, f.required ? 'Có' : 'Không', f.isPii ? 'PII' : '—'
      ]),
      true,
      `thiet-ke-bieu-mau-${code}`
    )
  }, [code, title, fields]);

  return (
    <div className="DesignerGrid form-workspace" aria-busy={saving}>
      <div>
        <div className="card">
          <div className="card-header">
            <div>
              <h2 className="card-title">{isEdit ? `Chỉnh sửa Biểu mẫu ${code}` : 'Trình Thiết kế Biểu mẫu Động'}</h2>
              <div className="muted">Cấu hình trường, regex kiểm tra hợp lệ, điều kiện ẩn/hiện &amp; quy trình duyệt đa cấp</div>
            </div>
            <div className="form-action-slot">
              <FormInlineBusy active={saving} label="Đang lưu biểu mẫu…" />
              <button type="button" className="btn ghost sm" disabled={saving} onClick={() => saveForm(false)}>
                <Save size={14} /> {isEdit ? 'Lưu Phiên bản mới' : 'Lưu Nháp'}
              </button>
              <button type="button" className="btn sm" disabled={saving} onClick={() => saveForm(true)}>
                <CheckCircle size={14} /> Lưu &amp; Phát hành
              </button>
            </div>
          </div>

          <div className="form-grid">
            <div className="field-group">
              <label>Mã biểu mẫu *</label>
              <input value={code} disabled={isEdit} onChange={(e) => setCode(e.target.value)} placeholder="VD: FORM-ADVANCE" />
            </div>
            <div className="field-group">
              <label>Tiêu đề biểu mẫu *</label>
              <input value={title} onChange={(e) => setTitle(e.target.value)} placeholder="VD: Phiếu Đề nghị Tạm ứng Dự án" />
            </div>
            <div className="field-group">
              <label>Nhóm biểu mẫu</label>
              <select
                value={category}
                onChange={(e) => {
                  const nextCategory = e.target.value;
                  setCategory(nextCategory);
                  const matched = categories.find((c) => c.name === nextCategory);
                  setCategoryId(matched?.id ?? null);
                }}
              >
                <option value="Nghiệp vụ">Nghiệp vụ</option>
                {categories.map((c) => <option key={c.id} value={c.name}>{c.name}</option>)}
              </select>
            </div>
            <div className="field-group">
              <label>Quy trình Phê duyệt Đa cấp mặc định</label>
              <select value={defaultWorkflowId} disabled={workflowLocked} title={workflowLocked ? 'Quản lý trở lên được đổi quy trình duyệt' : undefined} onChange={(e) => setDefaultWorkflowId(e.target.value)}>
                <option value="">1 cấp mặc định</option>
                {workflows.map((w) => <option key={w.id} value={w.id}>{w.name} ({w.stepsCount} bước)</option>)}
              </select>
            </div>
            <div className="field-group">
              <label>Đơn vị / Phòng ban sở hữu</label>
              <select value={orgUnitId} onChange={(e) => setOrgUnitId(e.target.value)}>
                <option value="">Toàn hệ thống</option>
                {orgUnits.map((u) => <option key={u.id} value={u.id}>{u.unitName} ({u.unitCode})</option>)}
              </select>
            </div>
            <div className="field-group">
              <label>Slug công khai (/f/:slug)</label>
              <input value={publicSlug} disabled={isEdit} onChange={(e) => setPublicSlug(e.target.value)} placeholder="tu-dong-neu-bo-trong" />
            </div>
          </div>

          <div className="field-group">
            <label>Mô tả hướng dẫn người nộp</label>
            <input value={description} onChange={(e) => setDescription(e.target.value)} placeholder="Mô tả ngắn gọn mục đích biểu mẫu..." />
          </div>

          {isEdit && (
            <div className="field-group">
              <label>Ghi chú thay đổi phiên bản (Versioning Log)</label>
              <input value={changeSummary} onChange={(e) => setChangeSummary(e.target.value)} placeholder="VD: Thêm kiểm tra regex số điện thoại và điều kiện hóa đơn GTGT" />
            </div>
          )}

          <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, cursor: 'pointer', fontSize: 12.5 }}>
            <input type="checkbox" checked={requirePiiConsent} onChange={(e) => setRequirePiiConsent(e.target.checked)} />
            Bắt buộc người nộp đồng ý xử lý dữ liệu cá nhân (Nghị định 13/2023/NĐ-CP)
          </label>
        </div>

        <div className="card">
          <div className="card-header">
            <div>
              <h2 className="card-title">Danh sách Trường Dữ liệu ({fields.length})</h2>
              <div className="muted">Kéo thả tay cầm ⋮⋮ hoặc dùng nút mũi tên để sắp xếp thứ tự trường</div>
            </div>
            <button type="button" className="btn sm" onClick={() => setFields((prev) => [...prev, emptyField()])}>
              <Plus size={14} /> Thêm trường
            </button>
          </div>

          <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginBottom: 12, padding: 8, background: 'var(--brand-soft)', borderRadius: 8, border: '1px solid var(--brand-border)' }}>
            <span className="muted" style={{ fontSize: 11.5, alignSelf: 'center', fontWeight: 700, color: 'var(--brand)' }}>Thêm nhanh:</span>
            {[
              { type: 'text', label: 'Văn bản' },
              { type: 'currency', label: 'Tiền tệ VNĐ' },
              { type: 'date', label: 'Ngày' },
              { type: 'select', label: 'Dropdown' },
              { type: 'lookup_master', label: 'Tra cứu Master' },
              { type: 'computed', label: 'Công thức tự tính' },
              { type: 'repeater_table', label: 'Bảng dòng lặp' },
              { type: 'signature', label: 'Chữ ký số' }
            ].map((p) => (
              <button key={p.type} type="button" className="btn ghost xs" onClick={() => setFields((prev) => [...prev, emptyField(p.type, p.label)])}>
                + {p.label}
              </button>
            ))}
          </div>

          <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            {fields.map((f, idx) => (
              <div
                key={idx}
                className="form-designer-step"
                draggable
                onDragStart={() => setDragIdx(idx)}
                onDragOver={(e) => e.preventDefault()}
                onDrop={() => handleDropReorder(idx)}
                style={{
                  padding: 12, borderRadius: 10,
                  border: dragIdx === idx ? '2px dashed var(--brand)' : '1px solid var(--border)',
                  background: 'var(--surface-subtle)'
                }}
              >
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                  <strong className="mono" style={{ fontSize: 12, display: 'inline-flex', alignItems: 'center', gap: 6, cursor: 'grab' }}>
                    <GripVertical size={14} color="var(--text-muted)" /> #{idx + 1} · {f.name || '(tự sinh mã khóa)'}
                  </strong>
                  <div style={{ display: 'flex', gap: 4 }}>
                    <button type="button" className="btn ghost xs" disabled={idx === 0} aria-label="Di chuyển trường lên" onClick={() => moveField(idx, -1)}><ArrowUp size={12} /></button>
                    <button type="button" className="btn ghost xs" disabled={idx === fields.length - 1} aria-label="Di chuyển trường xuống" onClick={() => moveField(idx, 1)}><ArrowDown size={12} /></button>
                    <button type="button" className="btn danger xs" disabled={fields.length <= 1} aria-label="Xóa trường" onClick={() => setFields((p) => p.filter((_, i) => i !== idx))}><Trash2 size={12} /></button>
                  </div>
                </div>

                <div className="form-grid">
                  <div className="field-group">
                    <label>Nhãn hiển thị *</label>
                    <input value={f.label} onChange={(e) => updateField(idx, { label: e.target.value })} />
                  </div>
                  <div className="field-group">
                    <label>Khóa trường (key)</label>
                    <input value={f.name} onChange={(e) => updateField(idx, { name: e.target.value })} placeholder="vd: customerPhone" />
                  </div>
                  <div className="field-group">
                    <label>Kiểu trường</label>
                    <select value={f.type} onChange={(e) => updateField(idx, { type: e.target.value })}>
                      {FIELD_TYPES.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
                    </select>
                  </div>
                  <div className="field-group">
                    <label>Gợi ý nhập (Placeholder)</label>
                    <input value={f.placeholder} onChange={(e) => updateField(idx, { placeholder: e.target.value })} />
                  </div>
                </div>

                {['select', 'radio'].includes(f.type) && (
                  <div className="field-group">
                    <label>Các lựa chọn (phân tách bằng dấu phẩy)</label>
                    <input value={f.optionsText} onChange={(e) => updateField(idx, { optionsText: e.target.value })} placeholder="Lựa chọn 1, Lựa chọn 2, Lựa chọn 3" />
                  </div>
                )}

                {f.type === 'repeater_table' && (
                  <div className="field-group">
                    <label>Cấu trúc cột bảng kê (mã:Nhãn:kiểu, phân tách bằng dấu phẩy)</label>
                    <input value={f.columnsText || ''} onChange={(e) => updateField(idx, { columnsText: e.target.value })} placeholder={DEFAULT_REPEATER_COLS} />
                  </div>
                )}

                {f.type === 'lookup_master' && (
                  <div className="field-group">
                    <label>Bảng từ điển Lookup Master</label>
                    <select value={f.lookupCode} onChange={(e) => updateField(idx, { lookupCode: e.target.value })}>
                      <option value="DEALER_BRANCH">DEALER_BRANCH — Showroom &amp; Đại lý</option>
                      <option value="WAREHOUSE_HUB">WAREHOUSE_HUB — Kho trung chuyển</option>
                      <option value="COST_CENTER">COST_CENTER — Trung tâm chi phí</option>
                    </select>
                  </div>
                )}

                {f.type === 'computed' && (
                  <div className="field-group">
                    <label>Công thức tính tự động (VD: quantity * unitPrice)</label>
                    <input value={f.formula} onChange={(e) => updateField(idx, { formula: e.target.value })} placeholder="amount * 1.1" />
                  </div>
                )}

                <div className="form-grid">
                  <div className="field-group">
                    <label>Regex kiểm tra (tùy chọn)</label>
                    <input value={f.pattern} onChange={(e) => updateField(idx, { pattern: e.target.value })} placeholder="^0\\d{9,10}$" />
                  </div>
                  <div className="field-group">
                    <label>Thông báo lỗi Regex</label>
                    <input value={f.errorMessage} onChange={(e) => updateField(idx, { errorMessage: e.target.value })} placeholder="Số điện thoại chưa đúng" />
                  </div>
                </div>

                {['number', 'currency'].includes(f.type) && (
                  <div className="form-grid">
                    <div className="field-group"><label>Giá trị tối thiểu (Min)</label><input type="number" value={f.min} onChange={(e) => updateField(idx, { min: e.target.value })} /></div>
                    <div className="field-group"><label>Giá trị tối đa (Max)</label><input type="number" value={f.max} onChange={(e) => updateField(idx, { max: e.target.value })} /></div>
                  </div>
                )}

                <div style={{ padding: 8, background: '#fff', borderRadius: 8, border: '1px dashed var(--border-strong)', marginBottom: 8 }}>
                  <div style={{ fontSize: 11.5, fontWeight: 700, marginBottom: 6, color: 'var(--brand)' }}>Quy tắc Điều kiện (Conditional Logic)</div>
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 0.7fr 1fr', gap: 6 }}>
                    <select value={f.condTarget} onChange={(e) => updateField(idx, { condTarget: e.target.value })}>
                      <option value="none">Không điều kiện</option>
                      <option value="visibleWhen">Chỉ HIỆN khi</option>
                      <option value="requiredWhen">BẮT BUỘC khi</option>
                    </select>
                    <input disabled={f.condTarget === 'none'} value={f.condField} onChange={(e) => updateField(idx, { condField: e.target.value })} placeholder="Tên trường nguồn" />
                    <select disabled={f.condTarget === 'none'} value={f.condOp} onChange={(e) => updateField(idx, { condOp: e.target.value })}>
                      <option value="eq">=</option>
                      <option value="neq">!=</option>
                      <option value="gte">&gt;=</option>
                      <option value="lte">&lt;=</option>
                      <option value="contains">chứa</option>
                    </select>
                    <input disabled={f.condTarget === 'none'} value={f.condValue} onChange={(e) => updateField(idx, { condValue: e.target.value })} placeholder="Giá trị so sánh" />
                  </div>
                </div>

                <div style={{ display: 'flex', gap: 16 }}>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
                    <input type="checkbox" checked={f.required} onChange={(e) => updateField(idx, { required: e.target.checked })} /> Bắt buộc nhập
                  </label>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
                    <input type="checkbox" checked={f.isPii} onChange={(e) => updateField(idx, { isPii: e.target.checked })} /> Dữ liệu nhạy cảm PII
                  </label>
                </div>
              </div>
            ))}
          </div>
        </div>

        <div className="card">
          <div className="card-header">
            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <ShieldCheck size={16} color="var(--teal)" />
              <div>
                <h2 className="card-title">Quy tắc Kiểm tra Chéo Liên trường (Cross-Field Rules)</h2>
                <div className="muted">Kiểm tra logic ngày / số tiền giữa 2 trường (VD: amount &lt;= budgetLimit)</div>
              </div>
            </div>
            <button
              type="button" className="btn ghost xs"
              onClick={() => setValidationRules((prev) => [...prev, { ruleName: `Quy tắc #${prev.length + 1}`, leftField: fields[1]?.name || 'amount', op: 'lte', rightField: fields[0]?.name || 'budgetLimit', errorMessage: 'Giá trị không hợp lệ theo quy tắc kiểm tra chéo.' }])}
            >
              <Plus size={12} /> Thêm quy tắc
            </button>
          </div>
          {validationRules.length === 0 ? (
            <div className="muted">Chưa có quy tắc kiểm tra chéo. Nhấn "+ Thêm quy tắc" để thiết lập.</div>
          ) : (
            <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
              {validationRules.map((r, rIdx) => (
                <div key={rIdx} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: 'var(--surface-subtle)' }}>
                  <div className="form-grid">
                    <div className="field-group"><label>Tên quy tắc</label><input value={r.ruleName} onChange={(e) => setValidationRules((prev) => prev.map((x, i) => i === rIdx ? { ...x, ruleName: e.target.value } : x))} /></div>
                    <div className="field-group"><label>Thông báo lỗi</label><input value={r.errorMessage || ''} onChange={(e) => setValidationRules((prev) => prev.map((x, i) => i === rIdx ? { ...x, errorMessage: e.target.value } : x))} /></div>
                  </div>
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 0.6fr 1fr auto', gap: 6, alignItems: 'center' }}>
                    <input value={r.leftField} onChange={(e) => setValidationRules((prev) => prev.map((x, i) => i === rIdx ? { ...x, leftField: e.target.value } : x))} placeholder="Trường trái (amount)" />
                    <select value={r.op} onChange={(e) => setValidationRules((prev) => prev.map((x, i) => i === rIdx ? { ...x, op: e.target.value } : x))}>
                      <option value="lte">&lt;=</option><option value="lt">&lt;</option><option value="gte">&gt;=</option><option value="gt">&gt;</option><option value="eq">=</option><option value="neq">!=</option>
                    </select>
                    <input value={r.rightField} onChange={(e) => setValidationRules((prev) => prev.map((x, i) => i === rIdx ? { ...x, rightField: e.target.value } : x))} placeholder="Trường phải (budgetLimit)" />
                    <button type="button" className="btn danger xs" onClick={() => setValidationRules((prev) => prev.filter((_, i) => i !== rIdx))}><Trash2 size={12} /></button>
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>

      <div>
        <div className="card" style={{ position: 'sticky', top: 72 }}>
          <div className="card-header">
            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <Eye size={16} color="var(--brand)" />
              <h2 className="card-title">Xem trước Tương tác Trực tiếp (Live Preview)</h2>
            </div>
            <span className="badge info">Interactive</span>
          </div>
          <div style={{ marginBottom: 12 }}>
            <div className="mono" style={{ fontSize: 11.5, color: 'var(--brand)', fontWeight: 700 }}>{code}</div>
            <h3 style={{ margin: '2px 0 4px' }}>{title || 'Tiêu đề biểu mẫu'}</h3>
            {description && <div className="muted">{description}</div>}
          </div>
          <DynamicFormRenderer fields={previewFields} validationRules={validationRules} values={previewValues} onChange={setPreviewValues} />
        </div>
      </div>
    </div>
  );
}
