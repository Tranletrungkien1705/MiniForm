import React, { useEffect, useMemo, useState } from 'react';
import { SuitePendingStage } from '../components/suiteMotion.jsx';
import { useNavigate } from 'react-router-dom';
import { apiFetch, exportTablePdf, exportTableXlsx, fmtDate, fmtVnd } from '../api';
import { StatusBadge } from '../components/StatusBadge';
import { useVinaPageExport } from '../vinacore-ui';
import { VinaScene } from '../scene/VinaScene.jsx';

const SOURCES = {
  dash: () => apiFetch('/api/forms/dashboard'),
  recent: () => apiFetch('/api/submissions?page=1&pageSize=200')
};
const nf = new Intl.NumberFormat('vi-VN');
const dayKey = (d) => new Date(d).toLocaleDateString('sv-SE');

// Mỗi khối tự tải và tự báo lỗi, một nguồn hỏng không làm trắng cả trang.
function Block({ of, state, retry, height = 90, children }) {
  const broken = of.filter((k) => state.failed[k]);
  if (broken.length) return <p className="pf-failed" role="alert">Không tải được phần này. <button type="button" onClick={() => broken.forEach(retry)}>Thử lại</button></p>;
  if (of.some((k) => !state.data[k])) return <div style={{ minHeight: height }}><SuitePendingStage compact scene="document" label={of.includes('recent') ? 'Đang tải phản hồi' : 'Đang tải hồ sơ'} className="pf-wait" /></div>;
  return children();
}

export default function DashboardPage() {
  const [state, setState] = useState({ data: {}, failed: {} });
  const navigate = useNavigate();

  const load = (key) => {
    setState((s) => ({ ...s, failed: { ...s.failed, [key]: false } }));
    return SOURCES[key]()
      .then((r) => setState((s) => ({ ...s, data: { ...s.data, [key]: r } })))
      .catch(() => setState((s) => ({ ...s, failed: { ...s.failed, [key]: true } })));
  };
  useEffect(() => { Object.keys(SOURCES).forEach(load); }, []);

  const { dash, recent } = state.data;

  useVinaPageExport({
    title: 'Tổng quan biểu mẫu và hồ sơ gần nhất',
    onExportExcel: () => exportTableXlsx('Tổng quan biểu mẫu và hồ sơ gần nhất', 'TongQuan',
      ['Mã hồ sơ', 'Mã biểu mẫu', 'Tên biểu mẫu', 'Người nộp', 'Email', 'Bước duyệt', 'Giá trị VNĐ', 'Thời gian nộp'],
      (dash?.recentSubmissions || []).map((s) => [s.submissionCode, s.formCode, s.formTitle, s.submitterName, s.submitterEmail || '', `${s.currentStepNo || 1}/${s.totalSteps || 1}`, String(s.normalizedAmountVnd || 0), fmtDate(s.submittedAt)]),
      'tong-quan-miniform'),
    onExportPdf: () => exportTablePdf('TỔNG QUAN BIỂU MẪU', dash ? `${dash.totalForms} biểu mẫu, ${dash.totalSubmissions} hồ sơ` : '',
      ['Mã hồ sơ', 'Biểu mẫu', 'Người nộp', 'Bước', 'Giá trị', 'Thời gian nộp'],
      (dash?.recentSubmissions || []).map((s) => [s.submissionCode, s.formTitle, s.submitterName, `${s.currentStepNo || 1}/${s.totalSteps || 1}`, s.normalizedAmountVnd ? fmtVnd(s.normalizedAmountVnd) : '', fmtDate(s.submittedAt)]),
      true, 'tong-quan-miniform')
  }, [dash]);

  const forms = useMemo(() => (dash?.byForm || []).filter((f) => f.count > 0).slice(0, 8), [dash]);
  const scene = useMemo(() => ({ rows: forms.map((f) => ({ value: f.count })) }), [forms]);
  const list = recent?.items || [];
  const days = Array.from({ length: 14 }, (_, i) => { const day = dayKey(Date.now() - (13 - i) * 864e5); const of = list.filter((s) => dayKey(s.submittedAt) === day); return { day, n: of.length }; });
  const week = days.slice(7).reduce((n, d) => n + d.n, 0);
  const before = days.slice(0, 7).reduce((n, d) => n + d.n, 0);
  const top = Math.max(1, ...days.map((d) => d.n));
  const path = days.map((d, i) => `${i ? 'L' : 'M'}${(i / 13) * 100},${40 - (d.n / top) * 36}`).join('');
  const todos = dash ? [
    { n: dash.pendingSubmissions, text: 'hồ sơ chờ duyệt', to: '/inbox' },
    { n: dash.breachedCount, text: 'hồ sơ quá hạn', to: '/submissions', late: true },
    { n: dash.returnedSubmissions, text: 'hồ sơ chờ người nộp bổ sung', to: '/submissions' },
    { n: dash.draftForms, text: 'biểu mẫu còn là bản nháp', to: '/forms' }
  ].filter((t) => t.n > 0) : [];
  const dm = (day) => `${day.slice(8)}/${day.slice(5, 7)}`;

  return (
    <div className="pf" data-dash="chan-troi">
      <section className="pf-sky">
        <VinaScene
          className="pf-scene"
          label="Đàn hạc giấy, mỗi con lớn là một biểu mẫu"
          load={() => import('../scene/paperflock.js')}
          data={scene}
          items={forms.map((f) => ({ label: f.title, note: `${nf.format(f.count)} phản hồi` }))}
          onPick={(i) => forms[i] && navigate(`/submissions?formId=${forms[i].formId}`)}
        />
        <header className="pf-head">
          <Block of={['recent']} state={state} retry={load} height={150}>
            {() => (
              <h1><b>{nf.format(week)}</b><span>Phản hồi mới trong 7 ngày<small>{week === before ? `Bằng 7 ngày trước đó` : `${week > before ? 'Tăng' : 'Giảm'} ${nf.format(Math.abs(week - before))} so với 7 ngày trước`}</small></span></h1>
            )}
          </Block>
          <Block of={['dash']} state={state} retry={load} height={44}>
            {() => todos.length === 0 ? <p>Không có hồ sơ nào đang chờ.</p> : (
              <ul className="pf-todo">
                {todos.map((t) => <li key={t.text}><button type="button" className={t.late ? 'late' : ''} onClick={() => navigate(t.to)}><b>{nf.format(t.n)}</b> {t.text}</button></li>)}
              </ul>
            )}
          </Block>
        </header>
        {dash && forms.length === 0 && <p className="pf-empty">Chưa có biểu mẫu nào nhận được phản hồi, nên trời chưa có hạc.</p>}
      </section>

      <section className="pf-land">
        <div className="pf-trend">
          <h2>Phản hồi 14 ngày qua</h2>
          <Block of={['recent']} state={state} retry={load} height={180}>
            {() => week + before === 0 ? <p>14 ngày qua chưa có phản hồi nào.</p> : (
              <figure>
                <svg viewBox="0 0 100 42" preserveAspectRatio="none" role="img" aria-label={days.filter((d) => d.n).map((d) => `${dm(d.day)}: ${d.n}`).join('; ')}>
                  <path className="fill" d={`${path}L100,42L0,42Z`} /><path className="line" d={path} />
                </svg>
                <figcaption><span>{dm(days[0].day)}</span><span>{`Cao nhất ${nf.format(top)} phản hồi, ngày ${dm(days.find((d) => d.n === top).day)}`}</span><span>{dm(days[13].day)}</span></figcaption>
              </figure>
            )}
          </Block>
          <h2>Được trả lời nhiều nhất</h2>
          <Block of={['dash']} state={state} retry={load} height={150}>
            {() => forms.length === 0 ? <p>Chưa có dữ liệu.</p> : (
              <ol className="pf-rank">{forms.slice(0, 5).map((f) => <li key={f.formId}><button type="button" onClick={() => navigate(`/submissions?formId=${f.formId}`)}><span>{f.title}</span><b>{nf.format(f.count)}</b></button></li>)}</ol>
            )}
          </Block>
        </div>
        <div>
          <h2>Vừa nộp</h2>
          <Block of={['dash']} state={state} retry={load} height={420}>
            {() => dash.recentSubmissions.length === 0 ? <p>Chưa có hồ sơ nào.</p> : (
              <ul className="pf-list">
                {dash.recentSubmissions.slice(0, 7).map((s) => (
                  <li key={s.id}>
                    <button type="button" onClick={() => navigate(`/submissions?open=${s.id}`)}>
                      <strong>{s.submitterName}</strong><StatusBadge status={s.status} />
                      <span>{s.formTitle}</span><time>{fmtDate(s.submittedAt)}</time>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </Block>
          <button type="button" className="pf-link" onClick={() => navigate('/submissions')}>Xem tất cả hồ sơ</button>
        </div>
      </section>
    </div>
  );
}
