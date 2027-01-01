import React, { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { SuitePendingStage, FormInlineBusy, useSuiteChrome, useSuiteMotionPolicy } from '../components/suiteMotion.jsx';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { CheckCircle2, Globe, Search, Send, Save, ArrowLeft, ClipboardList } from 'lucide-react';
import { apiFetch, exportTablePdf, exportTableXlsx, fmtDate } from '../api';
import DynamicFormRenderer, { InlineMediaField, buildFormMediaSvgDataUrl, validateFormFields } from '../components/DynamicFormRenderer';
import { StatusBadge } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';
import './public-form-customer.css';

export default function PublicFormPage({ standalone = false, notify }) {
  const publicRef = useSuiteChrome();
  const motionPolicy = useSuiteMotionPolicy();
  const { slug: routeSlug } = useParams();
  const navigate = useNavigate();
  const location = useLocation();
  const routeOwner = location.key + "|" + location.pathname + location.search + location.hash;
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
  const [trackBusy, setTrackBusy] = useState(false);
  const [trackMessage, setTrackMessage] = useState('');
  const [resubmitBusy, setResubmitBusy] = useState(false);
  const proofRef = useRef({ code: '', token: '' });
  const privateEpoch = useRef(0);
  const pageOwner = useRef(null);
  const trackedOwner = useRef(null);
  const trackRequest = useRef(null);
  const formEpoch = useRef(0);
  const submitFlight = useRef(false);
  const resubmitFlight = useRef(false);
  const livePath = () => window.location.pathname + window.location.search + window.location.hash;
  const normalizeProof = ({ code, token }) => ({ code: code.trim().toUpperCase(), token: /^[0-9a-fA-F]{12}$/.test(token.trim()) ? token.trim().toUpperCase() : '' });
  const captureOwner = () => ({ page: pageOwner.current, epoch: privateEpoch.current, proof: normalizeProof(proofRef.current) });
  const currentOwner = (owner) => Boolean(owner?.page && pageOwner.current === owner.page &&
    owner.epoch === privateEpoch.current && owner.page.path === livePath() && document.visibilityState !== 'hidden' &&
    owner.proof.code === normalizeProof(proofRef.current).code && owner.proof.token === normalizeProof(proofRef.current).token);
  const validProof = ({ code, token }) => Boolean(code && /^[0-9A-F]{12}$/.test(token));
  const invalidatePrivate = (clearProof = false) => {
    privateEpoch.current++;
    trackRequest.current?.abort();
    trackRequest.current = null;
    trackedOwner.current = null;
    setTracked(null);
    setResubmitVals({});
    setReceipt(null);
    setTrackBusy(false);
    setTrackMessage('');
    if (clearProof) {
      proofRef.current = { code: '', token: '' };
      setTrackCode('');
      setTrackToken('');
    }
  };
  const editProof = (name, value) => {
    invalidatePrivate();
    proofRef.current = { ...proofRef.current, [name]: value };
    if (name === 'code') setTrackCode(value);
    else setTrackToken(value);
  };
  useLayoutEffect(() => {
    pageOwner.current = { key: routeOwner, path: livePath() };
    invalidatePrivate(true);
    formEpoch.current++;
    setForm(null);
    setValues({});
    setFieldErrors({});
    setSubmitterName('');
    setSubmitterEmail('');
    setError('');
    return () => {
      pageOwner.current = null;
      privateEpoch.current++;
      formEpoch.current++;
      trackRequest.current?.abort();
    };
  }, [routeOwner]);
  useEffect(() => {
    const clear = () => invalidatePrivate(true);
    const hidden = () => { if (document.visibilityState === 'hidden') clear(); };
    window.addEventListener('pagehide', clear);
    window.addEventListener('popstate', clear);
    window.addEventListener('hashchange', clear);
    document.addEventListener('visibilitychange', hidden);
    return () => {
      window.removeEventListener('pagehide', clear);
      window.removeEventListener('popstate', clear);
      window.removeEventListener('hashchange', clear);
      document.removeEventListener('visibilitychange', hidden);
    };
  }, []);

  const loadForm = async (targetSlug) => {
    if (!targetSlug) return;
    const epoch = ++formEpoch.current;
    const owner = pageOwner.current;
    const slug = targetSlug.trim().toLowerCase();
    const current = () => owner && pageOwner.current === owner && owner.path === livePath() && epoch === formEpoch.current;
    setLoading(true);
    setError('');
    setForm(null);
    try {
      const f = await apiFetch('/api/public/forms/' + encodeURIComponent(slug), { cache: 'no-store' });
      if (!current()) return;
      if (!f || f.publicSlug !== slug) throw new Error('Không xác minh được biểu mẫu hiện tại.');
      setForm(f);
      setValues({});
      setFieldErrors({});
    } catch (e) {
      if (!current()) return;
      setForm(null);
      setError(e.message);
    } finally {
      if (current()) setLoading(false);
    }
  };

  useEffect(() => {
    const s = routeSlug || slugInput;
    setSlugInput(s);
    loadForm(s);
  }, [routeOwner]);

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
    if (!form || submitFlight.current || !pageOwner.current || pageOwner.current.path !== livePath()) return;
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

    const owner = captureOwner();
    if (!currentOwner(owner)) return;
    submitFlight.current = true;
    setSubmitting(true);
    setError('');
    setReceipt(null);
    try {
      const res = await apiFetch(`/api/public/forms/${encodeURIComponent(form.publicSlug)}/submit`, {
        method: 'POST',
        cache: 'no-store',
        body: JSON.stringify({
          submitterName,
          submitterEmail: submitterEmail || null,
          data: values,
          saveAsDraft,
          consentAccepted
        })
      });
      if (!currentOwner(owner)) return;
      if (!res || typeof res.submissionCode !== 'string' || !res.submissionCode ||
          typeof res.trackingToken !== 'string' || !/^[0-9A-F]{12}$/.test(res.trackingToken))
        throw new Error('Chưa xác minh được biên nhận. Không gửi lại tự động.');
      invalidatePrivate();
      proofRef.current = { code: res.submissionCode, token: res.trackingToken };
      setReceipt(res);
      setTrackCode(res.submissionCode);
      setTrackToken(res.trackingToken);
      notify?.(true, `Đã nộp hồ sơ ${res.submissionCode} thành công!`);
    } catch (e) {
      if (currentOwner(owner)) { setError(e.message); notify?.(false, e.message); }
    } finally {
      submitFlight.current = false;
      setSubmitting(false);
    }
  };

  const handleTrack = async () => {
    // A deliberate lookup replaces the previous private result, even A→B→A.
    invalidatePrivate();
    const owner = captureOwner();
    if (!currentOwner(owner) || !validProof(owner.proof)) {
      setTrackMessage('Nhập mã hồ sơ và mã tra cứu gồm 12 ký tự hệ thập lục phân.');
      return;
    }
    const controller = new AbortController();
    trackRequest.current = controller;
    setTrackBusy(true);
    try {
      const res = await apiFetch('/api/public/submissions/track/' + encodeURIComponent(owner.proof.code), {
        cache: 'no-store', redirect: 'error', _vcRefreshRetried: true, signal: controller.signal,
        headers: { 'X-Tracking-Token': owner.proof.token }
      });
      if (!currentOwner(owner) || trackRequest.current !== controller) return;
      if (!res || res.submissionCode !== owner.proof.code || typeof res.status !== 'string' ||
          !Array.isArray(res.tasks) || !Array.isArray(res.fields) ||
          !res.data || typeof res.data !== 'object' || Array.isArray(res.data))
        throw new Error('Invalid tracking response');
      trackedOwner.current = owner;
      setTracked(res);
      setResubmitVals(res.data);
    } catch (e) {
      if (currentOwner(owner) && trackRequest.current === controller)
        setTrackMessage('Không xác minh được hồ sơ và mã tra cứu. Vui lòng kiểm tra hoặc tra cứu lại.');
    } finally {
      if (currentOwner(owner) && trackRequest.current === controller) {
        trackRequest.current = null;
        setTrackBusy(false);
      }
    }
  };

  // Preserve the existing public resubmit action and data; no new authority.
  const handleResubmit = async () => {
    const owner = trackedOwner.current;
    if (!tracked || !currentOwner(owner) || tracked.submissionCode !== owner.proof.code ||
        !['ReturnedForRevision', 'Draft'].includes(tracked.status) || resubmitFlight.current) return;
    resubmitFlight.current = true;
    setResubmitBusy(true);
    try {
      const res = await apiFetch('/api/public/submissions/' + encodeURIComponent(owner.proof.code) + '/resubmit', {
        method: 'POST',
        cache: 'no-store',
        redirect: 'error',
        _vcRefreshRetried: true,
        headers: { 'X-Tracking-Token': owner.proof.token },
        body: JSON.stringify({ data: resubmitVals, note: 'Người nộp đã bổ sung đầy đủ thông tin' })
      });
      if (!currentOwner(owner)) return;
      if (!res || res.submissionCode !== owner.proof.code || !Number.isSafeInteger(res.id) || res.id <= 0 ||
          !Number.isSafeInteger(res.resubmitCount) || res.resubmitCount <= 0 || typeof res.status !== 'string')
        throw new Error('Unverified resubmit response');
      await handleTrack();
    } catch (e) {
      if (currentOwner(owner)) {
        invalidatePrivate();
        setTrackMessage('Chưa xác minh được kết quả bổ sung. Tra cứu lại trước khi thực hiện tiếp; không tự gửi lại.');
      }
    } finally {
      resubmitFlight.current = false;
      setResubmitBusy(false);
    }
  };

  return (
    <div ref={standalone ? publicRef : undefined} data-no-translate="true" className={standalone ? 'mf-public-customer' : undefined} data-form-motion={standalone ? ((motionPolicy & 2) ? "on" : "off") : undefined}>
      {standalone && (
        <div className="mf-public-header" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16 }}>
          <div className="mf-public-brand" style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <div style={{ width: 34, height: 34, borderRadius: 9, background: 'var(--brand)', color: '#fff', display: 'grid', placeItems: 'center', fontWeight: 800 }}><ClipboardList size={21} aria-hidden="true" /></div>
            <div>
              <strong style={{ fontSize: 15 }}>Cổng Tiếp nhận Biểu mẫu Công khai MiniForm</strong>
              <div className="muted">Điền biểu mẫu hoặc tra cứu hồ sơ đã nộp.</div>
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
        <div className="card mf-public-error" role={standalone ? 'alert' : undefined} style={{ borderLeft: '4px solid var(--err)', background: 'var(--err-bg)', color: 'var(--err)', fontWeight: 600 }}>
          {error}
        </div>
      )}

      {receipt && pageOwner.current?.path === livePath() && document.visibilityState !== "hidden" && (
        <div className="card mf-public-receipt" style={{ borderLeft: '5px solid var(--ok)', background: 'var(--ok-bg)' }}>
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

      <div className="card mf-public-form" aria-busy={standalone ? loading || submitting : undefined}>
        {loading ? (
          <SuitePendingStage compact scene="document" label="Đang tải biểu mẫu..." className="mf-public-loading form-pending" />
        ) : form ? (
          <>
            <div className="card-header mf-public-document-head">
              <div className="mf-public-document" style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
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
              <span className="badge ok">{standalone ? 'Đã phát hành' : 'Published'}</span>
            </div>

            <div className="form-grid" style={{ marginBottom: 12 }}>
              <div className="field-group">
                <label htmlFor={standalone ? 'mf-public-name' : undefined}>Họ và tên người nộp *</label>
                <input id={standalone ? 'mf-public-name' : undefined} aria-required={standalone ? true : undefined} value={submitterName} onChange={(e) => setSubmitterName(e.target.value)} placeholder="VD: Nguyễn Văn An" />
              </div>
              <div className="field-group">
                <label htmlFor={standalone ? 'mf-public-email' : undefined}>Email liên hệ (nhận thông báo tiến độ)</label>
                <input id={standalone ? 'mf-public-email' : undefined} type="email" value={submitterEmail} onChange={(e) => setSubmitterEmail(e.target.value)} placeholder="email@congty.vn" />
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
              <label className="mf-public-consent" style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 14, padding: 10, borderRadius: 8, background: 'var(--surface-subtle)', border: '1px solid var(--border)', fontSize: 12.5, cursor: 'pointer' }}>
                <input type="checkbox" checked={consentAccepted} onChange={(e) => setConsentAccepted(e.target.checked)} />
                <span>Tôi đồng ý cho tổ chức xử lý dữ liệu cá nhân trong biểu mẫu này theo quy định Nghị định 13/2023/NĐ-CP.</span>
              </label>
            )}

            <div className="mf-public-actions" style={{ display: 'flex', gap: 10, marginTop: 16 }}>
               <FormInlineBusy active={submitting} label="Đang gửi hồ sơ..." />
              <button type="button" className="btn" disabled={submitting} aria-busy={submitting} onClick={() => handleSubmit(false)}>
                <Send size={15} /> {submitting ? 'Đang gửi...' : 'Nộp hồ sơ chính thức'}
              </button>
              <button type="button" className="btn ghost" disabled={submitting} aria-busy={submitting} onClick={() => handleSubmit(true)}>
                <Save size={15} /> Lưu nháp (Draft)
              </button>
            </div>
          </>
        ) : (
          <div className="muted mf-public-empty">{standalone && error ? <>Chưa mở được biểu mẫu. Xem thông báo bên trên.</> : <>Không tìm thấy biểu mẫu công khai cho slug <code>{slugInput}</code>.</>}</div>
        )}
      </div>

      <div className="card mf-public-track" aria-busy={standalone ? trackBusy || resubmitBusy : undefined}>
        <div className="card-header mf-public-track-head">
          <div>
            <h2 className="card-title">Tra cứu Tiến độ &amp; Bổ sung Hồ sơ</h2>
            <div className="muted">Nhập mã hồ sơ (vd: SUB-2026-0004) để xem tiến độ duyệt hoặc nộp bổ sung khi bị trả sửa</div>
          </div>
          <div className="mf-public-track-controls" style={standalone ? undefined : { display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            {standalone && <label htmlFor="mf-public-track-code">Mã hồ sơ</label>}
            <input id={standalone ? 'mf-public-track-code' : undefined} value={trackCode} onChange={(e) => editProof("code", e.target.value)} placeholder="Mã hồ sơ (SUB-...)" />
            {standalone && <label htmlFor="mf-public-track-token">Mã tra cứu</label>}
            <input id={standalone ? 'mf-public-track-token' : undefined} type="password" autoComplete="off" value={trackToken} onChange={(e) => editProof("token", e.target.value)} placeholder="Mã tra cứu (TrackingToken)" />
            <button type="button" className="btn ghost sm" disabled={trackBusy || resubmitBusy} onClick={handleTrack}><Search size={14} /> Tra cứu</button>
          </div>
        </div>

        <div className="mf-public-track-state form-track-status"><FormInlineBusy active={trackBusy} label="Đang tra cứu hồ sơ..." />
          {trackMessage && !trackBusy && <div role="status" className="muted form-track-message">{trackMessage}</div>}
        </div>
        {tracked && currentOwner(trackedOwner.current) && (
          <div className="mf-public-track-result">
            <div className="mf-public-track-identity" style={{ display: 'flex', gap: 10, alignItems: 'center', marginBottom: 10 }}>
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
            <div className="mf-public-task-list" style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}>
              {(tracked.tasks || []).map((t) => (
                <div className="mf-public-task" key={t.stepNo} style={{ padding: '6px 10px', borderRadius: 8, border: '1px solid var(--border)', fontSize: 12 }}>
                  Bước {t.stepNo}: <strong>{t.stepName}</strong> · <StatusBadge status={t.status} /> · <span className="muted">{fmtDate(t.actedAt || t.dueAt)}</span>
                </div>
              ))}
            </div>
            {['ReturnedForRevision', 'Draft'].includes(tracked.status) && (
              <div className="mf-public-resubmit" style={{ padding: 12, borderRadius: 10, border: '1px solid var(--brand-border)', background: 'var(--brand-soft)' }}>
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
                <div className="form-resubmit-status"><FormInlineBusy active={resubmitBusy} label="Đang gửi bổ sung hồ sơ..." /></div>
                <button type="button" className="btn sm" style={{ marginTop: 10 }} disabled={resubmitBusy} aria-busy={resubmitBusy} onClick={handleResubmit}>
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
