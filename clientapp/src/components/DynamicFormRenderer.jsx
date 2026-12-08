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

export function validateFormFields(fields, values) {
  const errors = {};
  for (const f of fields || []) {
    if (f.visibleWhen && !evalFieldCondition(f.visibleWhen, values)) continue;
    const isReq = Boolean(f.required) || (f.requiredWhen ? evalFieldCondition(f.requiredWhen, values) : false);
    const v = values?.[f.name];
    const empty = v === undefined || v === null || (typeof v === 'string' && v.trim() === '');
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
  return errors;
}

export default function DynamicFormRenderer({ fields = [], values = {}, onChange, errors = {}, lookups = {}, readOnly = false }) {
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
    </div>
  );
}
