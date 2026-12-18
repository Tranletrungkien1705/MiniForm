import React, { useEffect, useMemo, useState } from 'react';

const MEDIA_URL_SPLIT_RE = /(?:\r?\n|;\s*(?=https?:|data:|\/)|,\s*(?=https?:|data:|\/))/i;

export function splitMediaUrls(raw) {
  return String(raw || '')
    .split(MEDIA_URL_SPLIT_RE)
    .map((s) => s.trim())
    .filter(Boolean);
}

export function classifyMediaUrl(url) {
  const u = String(url || '').trim();
  if (/^data:video\//i.test(u) || /\.(mp4|webm|ogg|mov)(?:[?#].*)?$/i.test(u)) return 'video';
  if (/^data:application\/pdf/i.test(u) || /\.pdf(?:[?#].*)?$/i.test(u)) return 'pdf';
  return 'image';
}

export function buildFormMediaSvgDataUrl(code = 'FORM', label = 'Hồ sơ') {
  const safeCode = String(code || 'FORM').slice(0, 16).replace(/[<>&"']/g, '');
  const safeLbl = String(label || 'Biểu mẫu').slice(0, 20).replace(/[<>&"']/g, '');
  const svg =
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 80">` +
    `<rect width="120" height="80" rx="8" fill="#ecfdf5"/>` +
    `<rect x="10" y="10" width="100" height="60" rx="6" fill="#ffffff" stroke="#a7f3d0"/>` +
    `<rect x="20" y="22" width="44" height="6" rx="3" fill="#00703c"/>` +
    `<rect x="20" y="34" width="76" height="5" rx="2.5" fill="#94a3b8"/>` +
    `<rect x="20" y="44" width="60" height="5" rx="2.5" fill="#cbd5e1"/>` +
    `<text x="60" y="63" text-anchor="middle" font-family="Arial,sans-serif" font-size="9" font-weight="700" fill="#00703c">${safeCode} · ${safeLbl}</text>` +
    `</svg>`;
  return `data:image/svg+xml;utf8,${encodeURIComponent(svg)}`;
}

export function InlineMediaField({ value = '', onChange, readOnly = false, fallbackCode = 'FILE' }) {
  const [urlDraft, setUrlDraft] = useState('');
  const items = splitMediaUrls(value);
  const fallback = buildFormMediaSvgDataUrl(fallbackCode, 'Đính kèm');

  const addEntry = (entry) => {
    const parts = splitMediaUrls(entry);
    if (parts.length === 0) return;
    const next = [...items];
    parts.forEach((p) => { if (!next.includes(p)) next.push(p); });
    onChange?.(next.join('\n'));
  };

  return (
    <div style={{ display: 'grid', gap: 8, padding: 10, border: '1px solid var(--border)', borderRadius: 8, background: 'var(--surface-subtle, #f8fafc)' }}>
      {!readOnly && (
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
          <input
            type="text"
            style={{ flex: 1, minWidth: 190 }}
            value={urlDraft}
            onChange={(e) => setUrlDraft(e.target.value)}
            placeholder="Dán URL Ảnh / Video / PDF hoặc data: URI..."
          />
          <button
            type="button"
            className="btn ghost sm"
            onClick={() => {
              if (!urlDraft.trim()) return;
              addEntry(urlDraft);
              setUrlDraft('');
            }}
          >
            + Thêm URL
          </button>
          <input
            type="file"
            accept="image/*,video/*,application/pdf"
            onChange={(e) => {
              const file = e.target.files?.[0];
              e.target.value = '';
              if (!file) return;
              const reader = new FileReader();
              reader.onload = () => addEntry(String(reader.result || ''));
              reader.readAsDataURL(file);
            }}
          />
        </div>
      )}
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
        {items.length === 0 ? (
          <img
            src={fallback}
            alt={fallbackCode}
            style={{ width: 72, height: 48, objectFit: 'cover', borderRadius: 6, border: '1px solid #cbd5e1', display: 'block' }}
          />
        ) : items.map((url, i) => {
          const kind = classifyMediaUrl(url);
          if (kind === 'video') {
            return (
              <video
                key={`${i}-v`}
                src={url}
                controls
                preload="metadata"
                style={{ width: 220, maxHeight: 135, borderRadius: 8, border: '1px solid #cbd5e1', background: '#0f172a' }}
              />
            );
          }
          if (kind === 'pdf') {
            return (
              <a
                key={`${i}-p`}
                href={url}
                target="_blank"
                rel="noopener noreferrer"
                className="btn ghost sm"
              >
                Tài liệu PDF #{i + 1} ↗
              </a>
            );
          }
          if (!/^(https?:|data:|\/)/i.test(url)) {
            return <span key={`${i}-t`} className="badge info">{url}</span>;
          }
          return (
            <img
              key={`${i}-img`}
              src={url}
              alt={`Tệp ${i + 1}`}
              style={{ width: 72, height: 48, objectFit: 'cover', borderRadius: 6, border: '1px solid #cbd5e1', display: 'block' }}
              onError={(e) => {
                e.currentTarget.onerror = null;
                e.currentTarget.src = fallback;
              }}
            />
          );
        })}
      </div>
    </div>
  );
}

export function evalFieldCondition(rule, values) {
  if (!rule || !rule.field) return true;
  const raw = values?.[rule.field];
  if (raw === undefined || raw === null || raw === '') {
    return rule.op === 'neq';
  }
  const str = typeof raw === 'boolean' ? (raw ? 'true' : 'false') : String(raw);
  if (['gt', 'gte', 'lt', 'lte'].includes(rule.op)) {
    const a = Number(str);
    const b = Number(rule.value);
    if (Number.isNaN(a) || Number.isNaN(b)) return false;
    if (rule.op === 'gt') return a > b;
    if (rule.op === 'gte') return a >= b;
    if (rule.op === 'lt') return a < b;
    return a <= b;
  }
  if (rule.op === 'eq') return str.toLowerCase() === String(rule.value ?? '').toLowerCase();
  if (rule.op === 'neq') return str.toLowerCase() !== String(rule.value ?? '').toLowerCase();
  if (rule.op === 'contains') return str.toLowerCase().includes(String(rule.value ?? '').toLowerCase());
  return true;
}

export function evalCrossRule(rule, values) {
  if (!rule || !rule.leftField || !rule.rightField) return true;
  const lv = values?.[rule.leftField];
  const rv = values?.[rule.rightField];
  if (lv === undefined || lv === null || lv === '' || rv === undefined || rv === null || rv === '') return true;
  const ln = Number(lv);
  const rn = Number(rv);
  if (!Number.isNaN(ln) && !Number.isNaN(rn)) {
    if (rule.op === 'gt') return ln > rn;
    if (rule.op === 'gte') return ln >= rn;
    if (rule.op === 'lt') return ln < rn;
    if (rule.op === 'lte') return ln <= rn;
    if (rule.op === 'eq') return ln === rn;
    if (rule.op === 'neq') return ln !== rn;
  }
  const ls = String(lv);
  const rs = String(rv);
  if (rule.op === 'eq') return ls.toLowerCase() === rs.toLowerCase();
  if (rule.op === 'neq') return ls.toLowerCase() !== rs.toLowerCase();
  return ls.localeCompare(rs) * (rule.op === 'lt' || rule.op === 'lte' ? 1 : -1) <= 0;
}

export function computeFieldValues(fields, values) {
  const res = {};
  for (const f of fields || []) {
    if (f.type === 'computed' && f.formula) {
      try {
        const expr = f.formula.replace(/[a-zA-Z_][a-zA-Z0-9_]*/g, (tok) => {
          const val = Number(values?.[tok]);
          return Number.isNaN(val) ? '0' : String(val);
        });
        if (/^[0-9+\-*/().\s]+$/.test(expr)) {
          // Safe arithmetic expression only
          // eslint-disable-next-line no-new-func
          const out = Function(`"use strict"; return (${expr});`)();
          res[f.name] = Number.isFinite(out) ? out : 0;
        }
      } catch {
        res[f.name] = 0;
      }
    }
  }
  return res;
}

export function validateFormFields(fields, values, validationRules = []) {
  const errors = {};
  const computedValues = computeFieldValues(fields, values);
  const effectiveValues = { ...values, ...computedValues };
  for (const f of fields || []) {
    if (f.visibleWhen && !evalFieldCondition(f.visibleWhen, effectiveValues)) continue;
    if (f.type === 'computed') continue;
    const isReq = Boolean(f.required) || (f.requiredWhen ? evalFieldCondition(f.requiredWhen, effectiveValues) : false);
    const v = effectiveValues?.[f.name];
    const empty = v === undefined || v === null || (typeof v === 'string' && v.trim() === '') || (Array.isArray(v) && v.length === 0);
    if (isReq && empty) {
      errors[f.name] = `Vui lòng nhập "${f.label}".`;
      continue;
    }
    if (empty) continue;
    if (f.type === 'number' || f.type === 'currency') {
      const n = Number(v);
      if (Number.isNaN(n)) {
        errors[f.name] = `"${f.label}" phải là giá trị số.`;
      } else {
        if (f.min !== undefined && f.min !== null && f.min !== '' && n < Number(f.min)) {
          errors[f.name] = `"${f.label}" phải >= ${f.min}.`;
        }
        if (f.max !== undefined && f.max !== null && f.max !== '' && n > Number(f.max)) {
          errors[f.name] = `"${f.label}" phải <= ${f.max}.`;
        }
      }
    }
    if (f.pattern && typeof v === 'string') {
      try {
        const re = new RegExp(f.pattern);
        if (!re.test(v)) {
          errors[f.name] = f.errorMessage || `"${f.label}" chưa đúng định dạng yêu cầu.`;
        }
      } catch { /* ignore invalid pattern */ }
    }
  }
  for (const rule of validationRules || []) {
    if (!evalCrossRule(rule, effectiveValues)) {
      errors[rule.leftField] = rule.errorMessage || `Vi phạm quy tắc: ${rule.ruleName || rule.leftField}`;
    }
  }
  return errors;
}

export default function DynamicFormRenderer({ fields = [], validationRules = [], values = {}, onChange, errors = {}, lookups = {}, readOnly = false }) {
  const computedValues = useMemo(() => computeFieldValues(fields, values), [fields, values]);

  useEffect(() => {
    if (readOnly || !onChange) return;
    const keys = Object.keys(computedValues);
    if (keys.length === 0) return;
    let changed = false;
    const next = { ...values };
    for (const k of keys) {
      if (next[k] !== computedValues[k]) {
        next[k] = computedValues[k];
        changed = true;
      }
    }
    if (changed) onChange(next);
  }, [computedValues, values, readOnly, onChange]);

  const setVal = (name, val) => {
    if (readOnly || !onChange) return;
    onChange({ ...values, [name]: val });
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
      {fields.map((f, idx) => {
        if (f.visibleWhen && !evalFieldCondition(f.visibleWhen, values)) return null;
        const isReq = Boolean(f.required) || (f.requiredWhen ? evalFieldCondition(f.requiredWhen, values) : false);
        const val = f.type === 'computed' ? (computedValues[f.name] ?? '') : (values?.[f.name] ?? '');
        const err = errors[f.name];

        return (
          <div key={`${f.name}-${idx}`} className="field-group" style={{ marginBottom: 0 }}>
            <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
              <span>{f.label}</span>
              {isReq && <span style={{ color: 'var(--err)' }}>*</span>}
              {f.isPii && <span className="badge info" style={{ fontSize: 10, padding: '0 6px' }}>PII NĐ13</span>}
              {f.requiredWhen && <span className="badge warn" style={{ fontSize: 10, padding: '0 6px' }}>Bắt buộc có điều kiện</span>}
            </label>

            {f.type === 'textarea' ? (
              <textarea
                rows={3}
                disabled={readOnly}
                placeholder={f.placeholder || ''}
                value={String(val)}
                onChange={(e) => setVal(f.name, e.target.value)}
              />
            ) : f.type === 'select' ? (
              <select disabled={readOnly} value={String(val)} onChange={(e) => setVal(f.name, e.target.value)}>
                <option value="">-- Chọn giá trị --</option>
                {(f.options || []).map((opt) => (
                  <option key={opt} value={opt}>{opt}</option>
                ))}
              </select>
            ) : f.type === 'lookup_master' ? (
              <select disabled={readOnly} value={String(val)} onChange={(e) => setVal(f.name, e.target.value)}>
                <option value="">-- Tra cứu Master ({f.lookupCode || 'Danh mục'}) --</option>
                {(lookups?.[f.lookupCode] || []).map((it) => (
                  <option key={it.itemCode} value={it.label}>{it.label} ({it.itemCode})</option>
                ))}
              </select>
            ) : f.type === 'radio' ? (
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12, paddingTop: 2 }}>
                {(f.options || ['Có', 'Không']).map((opt) => (
                  <label key={opt} style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontWeight: 500, cursor: 'pointer' }}>
                    <input type="radio" name={f.name} disabled={readOnly} checked={val === opt} onChange={() => setVal(f.name, opt)} />
                    {opt}
                  </label>
                ))}
              </div>
            ) : f.type === 'checkbox' ? (
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, fontWeight: 500, cursor: 'pointer', paddingTop: 2 }}>
                <input type="checkbox" disabled={readOnly} checked={Boolean(val)} onChange={(e) => setVal(f.name, e.target.checked)} />
                <span>{f.placeholder || 'Xác nhận lựa chọn này'}</span>
              </label>
            ) : f.type === 'file' ? (
              <InlineMediaField
                value={String(val || '')}
                readOnly={readOnly}
                fallbackCode={f.name}
                onChange={(next) => setVal(f.name, next)}
              />
            ) : f.type === 'signature' ? (
              <input
                type="text"
                disabled={readOnly}
                placeholder={f.placeholder || 'Nhập họ tên xác nhận chữ ký điện tử'}
                value={String(val)}
                onChange={(e) => setVal(f.name, e.target.value)}
                style={{ fontStyle: 'italic', borderStyle: 'dashed' }}
              />
            ) : f.type === 'currency' ? (
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="number"
                  style={{ flex: 1 }}
                  disabled={readOnly}
                  placeholder={f.placeholder || '0'}
                  value={val === undefined || val === null ? '' : String(val)}
                  onChange={(e) => setVal(f.name, e.target.value === '' ? '' : Number(e.target.value))}
                />
                <span className="badge gray">VNĐ</span>
              </div>
            ) : f.type === 'computed' ? (
              <input type="text" readOnly value={String(val)} style={{ background: '#f1f5f9', fontWeight: 700 }} />
            ) : f.type === 'repeater_table' ? (
              <RepeaterTableInput
                columns={f.columns?.length ? f.columns : [{ name: 'item', label: 'Hạng mục', type: 'text' }, { name: 'qty', label: 'Số lượng', type: 'number' }, { name: 'amount', label: 'Thành tiền', type: 'number' }]}
                rows={Array.isArray(val) ? val : []}
                readOnly={readOnly}
                onChange={(nextRows) => setVal(f.name, nextRows)}
              />
            ) : (
              <input
                type={f.type === 'number' ? 'number' : f.type === 'date' ? 'date' : f.type === 'datetime' ? 'datetime-local' : 'text'}
                disabled={readOnly}
                placeholder={f.placeholder || ''}
                value={val === undefined || val === null ? '' : String(val)}
                onChange={(e) => setVal(f.name, f.type === 'number' ? (e.target.value === '' ? '' : Number(e.target.value)) : e.target.value)}
              />
            )}

            {err && <div style={{ color: 'var(--err)', fontSize: 12, fontWeight: 600 }}>{err}</div>}
          </div>
        );
      })}
      {validationRules?.length > 0 && (
        <div className="muted" style={{ fontSize: 11.5, marginTop: 4 }}>
          Áp dụng {validationRules.length} quy tắc kiểm tra chéo liên trường.
        </div>
      )}
    </div>
  );
}

function RepeaterTableInput({ columns = [], rows = [], readOnly, onChange }) {
  const safeRows = Array.isArray(rows) ? rows : [];
  const addRow = () => {
    const empty = {};
    columns.forEach((c) => { empty[c.name] = c.type === 'number' ? 0 : ''; });
    onChange([...safeRows, empty]);
  };
  const updateCell = (rIdx, colName, rawVal, colType) => {
    const next = safeRows.map((row, idx) =>
      idx === rIdx ? { ...row, [colName]: colType === 'number' ? (rawVal === '' ? '' : Number(rawVal)) : rawVal } : row
    );
    onChange(next);
  };
  const removeRow = (rIdx) => onChange(safeRows.filter((_, idx) => idx !== rIdx));

  return (
    <div style={{ border: '1px solid var(--border)', borderRadius: 8, overflow: 'hidden', background: '#fff' }}>
      <div className="table-wrap" style={{ border: 'none', borderRadius: 0 }}>
        <table>
          <thead>
            <tr>
              <th style={{ width: 40 }}>#</th>
              {columns.map((c) => <th key={c.name}>{c.label}</th>)}
              {!readOnly && <th style={{ width: 60 }} />}
            </tr>
          </thead>
          <tbody>
            {safeRows.length === 0 ? (
              <tr>
                <td colSpan={columns.length + (readOnly ? 1 : 2)} className="muted" style={{ textAlign: 'center', padding: 12 }}>
                  Chưa có dòng dữ liệu.
                </td>
              </tr>
            ) : safeRows.map((row, rIdx) => (
              <tr key={rIdx}>
                <td className="mono muted">{rIdx + 1}</td>
                {columns.map((c) => (
                  <td key={c.name}>
                    <input
                      type={c.type === 'number' ? 'number' : 'text'}
                      disabled={readOnly}
                      style={{ width: '100%', padding: '5px 8px' }}
                      value={row?.[c.name] ?? ''}
                      onChange={(e) => updateCell(rIdx, c.name, e.target.value, c.type)}
                    />
                  </td>
                ))}
                {!readOnly && (
                  <td>
                    <button type="button" className="btn danger xs" onClick={() => removeRow(rIdx)}>Xóa</button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {!readOnly && (
        <div style={{ padding: 8, background: 'var(--surface-subtle)', borderTop: '1px solid var(--border)' }}>
          <button type="button" className="btn ghost xs" onClick={addRow}>+ Thêm dòng bảng kê</button>
        </div>
      )}
    </div>
  );
}
