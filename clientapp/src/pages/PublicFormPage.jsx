import React, { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { CheckCircle2, Globe, Search, Send, Save, ArrowLeft } from 'lucide-react';
import { apiFetch, exportTablePdf, exportTableXlsx, fmtDate } from '../api';
import DynamicFormRenderer, { InlineMediaField, buildFormMediaSvgDataUrl, validateFormFields } from '../components/DynamicFormRenderer';
import { StatusBadge } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';

export default function PublicFormPage({ standalone = false, notify }) {
  const { slug: routeSlug } = useParams();
  const navigate = useNavigate();
  const [slugInput, setSlugInput] = useState(routeSlug || 'de-nghi-tam-ung');
  const [form, setForm] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  const [submitterName, setSubmitterName] = useState('');
  const [submitterEmail, setSubmitterEmail] = useState('');
  const [values, setValues] = useState({});
  const [fieldErrors, setFieldErrors] = useState({});
  const [consentAccepted, setConsentAccepted] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [receipt, setReceipt] = useState(null);

  // Tracking & Resubmit
  const [trackCode, setTrackCode] = useState('');
  const [trackToken, setTrackToken] = useState('');
  const [tracked, setTracked] = useState(null);
  const [resubmitVals, setResubmitVals] = useState({});

  const loadForm = async (targetSlug) => {
    if (!targetSlug) return;
    setLoading(true);
    setError('');
    setReceipt(null);
    try {
      const f = await apiFetch('/api/public/forms/' + encodeURIComponent(targetSlug.trim()));
      setForm(f);
      setValues({});
      setFieldErrors({});
    } catch (e) {
      setForm(null);
      setError(e.message);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    const s = routeSlug || slugInput;
    setSlugInput(s);
    loadForm(s);
  }, [routeSlug]);

  useVinaPageExport({
    title: `Biểu mẫu Công khai: ${form?.title || slugInput}`,
    onExportExcel: () => {
      const flds = form?.fields || [];
      return exportTableXlsx(
        `Biểu mẫu Công khai: ${form?.title || slugInput}`,
        'BieuMauCongKhai',
        ['STT', 'Mã trường', 'Chỉ tiêu kê khai', 'Kiểu', 'Bắt buộc', 'Giá trị đang nhập'],
        flds.map((f, i) => [
          String(i + 1), f.name, f.label, f.type, f.required ? 'Bắt buộc' : 'Tùy chọn',
          values?.[f.name] !== undefined && values?.[f.name] !== null ? String(values[f.name]) : '—'
        ]),
        `bieu-mau-cong-khai-${form?.publicSlug || slugInput}`
      );
    },
    onExportPdf: () => {
      const flds = form?.fields || [];
      return exportTablePdf(
        `PHIẾU KÊ KHAI CÔNG KHAI: ${form?.title || slugInput}`,
        `Mã biểu mẫu: ${form?.code || slugInput} · Người nộp: ${submitterName || 'Chưa nhập'}`,
        ['STT', 'Chỉ tiêu kê khai', 'Kiểu', 'Giá trị'],
        flds.map((f, i) => [
          String(i + 1), f.label, f.type,
          values?.[f.name] !== undefined && values?.[f.name] !== null ? String(values[f.name]) : '—'
        ]),
        false,
        `bieu-mau-cong-khai-${form?.publicSlug || slugInput}`
      );
    }
  }, [form, slugInput, submitterName, values]);

  const handleSubmit = async (saveAsDraft = false) => {
    if (!form) return;
    if (!submitterName.trim()) {
      setError('Vui lòng nhập Họ và tên người nộp hồ sơ.');
      return;
    }
    if (!saveAsDraft) {
      const errs = validateFormFields(form.fields || [], values, form.validationRules || []);
      setFieldErrors(errs);
      if (Object.keys(errs).length > 0) {
        setError('Vui lòng kiểm tra lại các trường thông tin còn thiếu hoặc sai định dạng.');
        return;
      }
    }
    if (form.requirePiiConsent && !consentAccepted) {
      setError('Vui lòng tích đồng ý xử lý dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP.');
      return;
    }

    setSubmitting(true);
    setError('');
    try {
      const res = await apiFetch(`/api/public/forms/${encodeURIComponent(form.publicSlug)}/submit`, {
        method: 'POST',
        body: JSON.stringify({
          submitterName,
          submitterEmail: submitterEmail || null,
          data: values,
          saveAsDraft,
          consentAccepted
        })
      });
      setReceipt(res);
      setTrackCode(res.submissionCode);
      setTrackToken(res.trackingToken || '');
      notify?.(true, `Đã nộp hồ sơ ${res.submissionCode} thành công!`);
    } catch (e) {
      setError(e.message);
      notify?.(false, e.message);
    } finally {
      setSubmitting(false);
    }
  };

  const handleTrack = async () => {
    if (!trackCode.trim() || !trackToken.trim()) {
      notify?.(false, 'Vui lòng nhập đầy đủ Mã hồ sơ và Mã tra cứu (TrackingToken).');
      return;
    }
    try {
      const res = await apiFetch(
        '/api/public/submissions/track/' + encodeURIComponent(trackCode.trim()) +
        '?trackingToken=' + encodeURIComponent(trackToken.trim())
      );
      setTracked(res);
      setResubmitVals(res.data || {});
    } catch (e) {
      setTracked(null);
      notify?.(false, e.message);
    }
  };

  const handleResubmit = async () => {
    if (!tracked) return;
    try {
      await apiFetch(`/api/public/submissions/${encodeURIComponent(tracked.submissionCode)}/resubmit`, {
        method: 'POST',
        body: JSON.stringify({ data: resubmitVals, note: 'Người nộp đã bổ sung đầy đủ thông tin', trackingToken: trackToken.trim() })
      });
      notify?.(true, `Đã nộp bổ sung hồ sơ ${tracked.submissionCode}.`);
      handleTrack();
    } catch (e) {
      notify?.(false, e.message);
    }
  };

  return (
    <div style={standalone ? { maxWidth: 880, margin: '28px auto', padding: '0 16px' } : undefined}>
      {standalone && (
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16 }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <div style={{ width: 34, height: 34, borderRadius: 9, background: 'var(--brand)', color: '#fff', display: 'grid', placeItems: 'center', fontWeight: 800 }}>MF</div>
            <div>
              <strong style={{ fontSize: 15 }}>Cổng Tiếp nhận Biểu mẫu Công khai MiniForm</strong>
              <div className="muted">Không yêu cầu đăng nhập quản trị · Bảo mật NĐ 13/2023</div>
            </div>
          </div>
          <button type="button" className="btn ghost sm" onClick={() => navigate('/')}>
            <ArrowLeft size={14} /> Về trang quản trị
          </button>
        </div>
      )}

      {!standalone && (
        <div className="toolbar">
          <div>
            <h1 style={{ margin: 0 }}>Cổng Biểu mẫu Công khai (/f/:slug)</h1>
            <div className="muted">Kiểm thử giao diện điền công khai, logic rẽ nhánh &amp; tra cứu hồ sơ</div>
          </div>
          <div className="sp" />
          <input
            style={{ width: 230 }}
            value={slugInput}
            onChange={(e) => setSlugInput(e.target.value)}
            placeholder="Nhập slug (vd: de-nghi-tam-ung)"
          />
          <button type="button" className="btn sm" onClick={() => navigate(`/f/${slugInput.trim()}`)}>
            <Globe size={14} /> Mở URL /f/:slug
          </button>
        </div>
      )}

      {error && (
        <div className="card" style={{ borderLeft: '4px solid var(--err)', background: 'var(--err-bg)', color: 'var(--err)', fontWeight: 600 }}>
          {error}
        </div>
      )}

      {receipt && (
        <div className="card" style={{ borderLeft: '5px solid var(--ok)', background: 'var(--ok-bg)' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, color: 'var(--ok)', fontWeight: 800, fontSize: 15 }}>
            <CheckCircle2 size={18} /> Đã tiếp nhận hồ sơ thành công!
          </div>
          <div style={{ marginTop: 8, fontSize: 13 }}>
            Mã hồ sơ: <strong className="mono">{receipt.submissionCode}</strong> · Mã tra cứu: <strong className="mono">{receipt.trackingToken}</strong> · Trạng thái: <StatusBadge status={receipt.status} />
          </div>
          <div className="muted" style={{ marginTop: 4 }}>
            SHA-256 kiểm toàn vẹn: <span className="mono">{receipt.payloadSha256?.slice(0, 24)}…</span>
          </div>
        </div>
      )}

      <div className="card">
        {loading ? (
          <div>Đang tải biểu mẫu...</div>
        ) : form ? (
          <>
            <div className="card-header">
              <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
                <img
                  src={form.thumbnailUrl || buildFormMediaSvgDataUrl(form.code || 'FORM', form.category || 'Biểu mẫu')}
                  alt={form.title || form.code}
                  style={{ width: 72, height: 48, objectFit: 'cover', borderRadius: 8, border: '1px solid #cbd5e1', flexShrink: 0 }}
                  onError={(e) => {
                    e.currentTarget.onerror = null;
                    e.currentTarget.src = buildFormMediaSvgDataUrl(form.code || 'FORM', 'Biểu mẫu');
                  }}
                />
                <div>
                  <div className="mono" style={{ fontSize: 11.5, color: 'var(--brand)', fontWeight: 700 }}>{form.code} · v{form.version} · {form.category}</div>
                  <h2 style={{ margin: '2px 0' }}>{form.title}</h2>
                  {form.description && <div className="muted">{form.description}</div>}
                </div>
              </div>
              <span className="badge ok">Published</span>
            </div>

            <div className="form-grid" style={{ marginBottom: 12 }}>
              <div className="field-group">
                <label>Họ và tên người nộp *</label>
                <input value={submitterName} onChange={(e) => setSubmitterName(e.target.value)} placeholder="VD: Nguyễn Văn An" />
              </div>
              <div className="field-group">
                <label>Email liên hệ (nhận thông báo tiến độ)</label>
                <input type="email" value={submitterEmail} onChange={(e) => setSubmitterEmail(e.target.value)} placeholder="email@congty.vn" />
              </div>
            </div>

            <DynamicFormRenderer
              fields={form.fields || []}
              validationRules={form.validationRules || []}
              values={values}
              onChange={setValues}
              errors={fieldErrors}
              lookups={form.lookups || {}}
            />

            <div className="field-group" style={{ marginTop: 12 }}>
              <label>Tài liệu / Ảnh / Video minh chứng đính kèm (URL hoặc Tệp data: URI)</label>
              <InlineMediaField
                value={values.__mediaAttachments || ''}
                fallbackCode={form.code || 'FORM'}
                onChange={(next) => setValues((prev) => ({ ...prev, __mediaAttachments: next }))}
              />
            </div>

            {form.requirePiiConsent && (
              <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 14, padding: 10, borderRadius: 8, background: 'var(--surface-subtle)', border: '1px solid var(--border)', fontSize: 12.5, cursor: 'pointer' }}>
                <input type="checkbox" checked={consentAccepted} onChange={(e) => setConsentAccepted(e.target.checked)} />
                <span>Tôi đồng ý cho tổ chức xử lý dữ liệu cá nhân trong biểu mẫu này theo quy định Nghị định 13/2023/NĐ-CP.</span>
              </label>
            )}

            <div style={{ display: 'flex', gap: 10, marginTop: 16 }}>
              <button type="button" className="btn" disabled={submitting} onClick={() => handleSubmit(false)}>
                <Send size={15} /> {submitting ? 'Đang gửi...' : 'Nộp hồ sơ chính thức'}
              </button>
              <button type="button" className="btn ghost" disabled={submitting} onClick={() => handleSubmit(true)}>
                <Save size={15} /> Lưu nháp (Draft)
              </button>
            </div>
          </>
        ) : (
          <div className="muted">Không tìm thấy biểu mẫu công khai cho slug <code>{slugInput}</code>.</div>
        )}
      </div>

      <div className="card">
        <div className="card-header">
          <div>
            <h2 className="card-title">Tra cứu Tiến độ &amp; Bổ sung Hồ sơ</h2>
            <div className="muted">Nhập mã hồ sơ (vd: SUB-2026-0004) để xem tiến độ duyệt hoặc nộp bổ sung khi bị trả sửa</div>
          </div>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <input value={trackCode} onChange={(e) => setTrackCode(e.target.value)} placeholder="Mã hồ sơ (SUB-...)" />
            <input value={trackToken} onChange={(e) => setTrackToken(e.target.value)} placeholder="Mã tra cứu (TrackingToken)" />
            <button type="button" className="btn ghost sm" onClick={handleTrack}><Search size={14} /> Tra cứu</button>
          </div>
        </div>

        {tracked && (
          <div>
            <div style={{ display: 'flex', gap: 10, alignItems: 'center', marginBottom: 10 }}>
              <strong className="mono">{tracked.submissionCode}</strong>
              <span>{tracked.formTitle}</span>
              <StatusBadge status={tracked.status} />
            </div>
            {tracked.reviewNote && (
              <div style={{ padding: 10, borderRadius: 8, background: 'var(--warn-bg)', marginBottom: 12, fontSize: 12.5 }}>
                <strong>Ghi chú thẩm định:</strong> {tracked.reviewNote}
              </div>
            )}
            {tracked.data?.__mediaAttachments && (
              <div style={{ marginBottom: 12 }}>
                <div style={{ fontSize: 12.5, fontWeight: 600, marginBottom: 6 }}>Tài liệu / Ảnh / Video đã đính kèm:</div>
                <InlineMediaField value={tracked.data.__mediaAttachments} readOnly fallbackCode={tracked.submissionCode} />
              </div>
            )}
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}>
              {(tracked.tasks || []).map((t) => (
                <div key={t.stepNo} style={{ padding: '6px 10px', borderRadius: 8, border: '1px solid var(--border)', fontSize: 12 }}>
                  Bước {t.stepNo}: <strong>{t.stepName}</strong> · <StatusBadge status={t.status} /> · <span className="muted">{fmtDate(t.actedAt || t.dueAt)}</span>
                </div>
              ))}
            </div>
            {['ReturnedForRevision', 'Draft'].includes(tracked.status) && (
              <div style={{ padding: 12, borderRadius: 10, border: '1px solid var(--brand-border)', background: 'var(--brand-soft)' }}>
                <strong style={{ display: 'block', marginBottom: 8 }}>
                  {tracked.status === 'Draft' ? 'Tiếp tục hoàn thiện bản nháp & Nộp hồ sơ' : 'Bổ sung lại thông tin & Gửi duyệt tiếp'}
                </strong>
                <DynamicFormRenderer
                  fields={tracked.fields || []}
                  validationRules={tracked.validationRules || []}
                  values={resubmitVals}
                  onChange={setResubmitVals}
                  lookups={tracked.lookups || {}}
                />
                <button type="button" className="btn sm" style={{ marginTop: 10 }} onClick={handleResubmit}>
                  <Send size={14} /> {tracked.status === 'Draft' ? 'Gửi duyệt hồ sơ nháp' : 'Nộp bổ sung ngay'}
                </button>
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  );
}
