import React, { useMemo } from 'react';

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

export function validateFormFields(fields, values, validationRules = []) {
  const errors = {};
  for (const f of fields || []) {
    if (f.visibleWhen && !evalFieldCondition(f.visibleWhen, values)) continue;
    const isReq = Boolean(f.required) || (f.requiredWhen ? evalFieldCondition(f.requiredWhen, values) : false);
    const v = values?.[f.name];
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
    if (!evalCrossRule(rule, values)) {
      errors[rule.leftField] = rule.errorMessage || `Vi phạm quy tắc: ${rule.ruleName || rule.leftField}`;
    }
  }
  return errors;
}

export default function DynamicFormRenderer({ fields = [], validationRules = [], values = {}, onChange, errors = {}, lookups = {}, readOnly = false }) {
  const computedValues = useMemo(() => {
    const res = {};
    for (const f of fields) {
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
  }, [fields, values]);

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
              <input
                type="file"
                disabled={readOnly}
                onChange={(e) => {
                  const file = e.target.files?.[0];
                  setVal(f.name, file ? `${file.name} (${Math.round(file.size / 1024)} KB)` : '');
                }}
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
