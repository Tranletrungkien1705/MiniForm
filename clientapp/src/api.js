let onUnauthorizedHandler = null;
export function setUnauthorizedHandler(fn) {
  onUnauthorizedHandler = fn;
}

export function slugifyFileName(title, fallback = 'miniform-du-lieu') {
  const slug = String(title || '')
    .toLowerCase()
    .replace(/đ/g, 'd')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/(^-|-$)/g, '');
  return slug || fallback;
}

export async function apiFetch(url, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (options.body && !(options.body instanceof FormData) && !headers['Content-Type']) {
    headers['Content-Type'] = 'application/json';
  }
  const resp = await fetch(url, {
    credentials: 'same-origin',
    ...options,
    headers
  });
  if (resp.status === 401 && !url.startsWith('/api/auth/')) {
    onUnauthorizedHandler?.();
    const err = new Error('AUTH_REQUIRED');
    err.status = 401;
    throw err;
  }
  const text = await resp.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (!resp.ok) {
    const msg = (data && data.error) ? data.error : `Lỗi máy chủ (${resp.status})`;
    const err = new Error(msg);
    err.status = resp.status;
    throw err;
  }
  return data;
}

export async function downloadFile(url, fallbackName, options = {}) {
  const resp = await fetch(url, { credentials: 'same-origin', ...options });
  if (resp.status === 401) {
    onUnauthorizedHandler?.();
    const err = new Error('AUTH_REQUIRED');
    err.status = 401;
    throw err;
  }
  if (!resp.ok) {
    let msg = `Không thể tải tệp (${resp.status})`;
    try {
      const j = await resp.json();
      if (j?.error) msg = j.error;
    } catch (err) {
      console.warn('[MiniForm] export error response is not JSON:', err?.message || err);
    }
    throw new Error(msg);
  }
  const blob = await resp.blob();
  const cd = resp.headers.get('Content-Disposition') || '';
  const match = cd.match(/filename\*?=(?:UTF-8'')?["']?([^"';\n]+)["']?/i);
  const fileName = match ? decodeURIComponent(match[1]) : fallbackName;
  const href = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = href;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(href), 1500);
}

export async function exportTableXlsx(title, sheetName, columns, rows, fileName = null) {
  const safeBase = slugifyFileName(fileName || title || sheetName, 'miniform-du-lieu');
  return downloadFile('/api/v1/export/table.xlsx', `${safeBase}.xlsx`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ title, sheetName, columns, rows, fileName: `${safeBase}.xlsx` })
  });
}

export async function exportTablePdf(title, subtitle, columns, rows, landscape = null, fileName = null) {
  const safeBase = slugifyFileName(fileName || title, 'miniform-bao-cao');
  return downloadFile('/api/v1/export/table.pdf', `${safeBase}.pdf`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ title, subtitle, columns, rows, landscape, fileName: `${safeBase}.pdf` })
  });
}

export function fmtDate(val) {
  if (!val) return '—';
  const d = new Date(val);
  if (Number.isNaN(d.getTime())) return String(val);
  return d.toLocaleString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

export function fmtVnd(val) {
  if (val === null || val === undefined || val === '') return '—';
  const n = Number(val);
  if (Number.isNaN(n)) return String(val);
  return n.toLocaleString('vi-VN') + ' ₫';
}

const hasRole = (session, allowed) => (session?.roles || []).some((r) => allowed.includes(String(r).toLowerCase()));
/** Khớp AccessRules ở máy chủ: máy chủ vẫn là nơi chặn thật, đây chỉ để không hiện nút bấm rồi mới báo lỗi. */
export const isAdmin = (session) => hasRole(session, ['admin', 'superadmin', 'systemtenantadmin']);
export const isManager = (session) => isAdmin(session) || hasRole(session, ['manager', 'director']);
export const isMe = (session, email) => String(email || '').toLowerCase() === String(session?.email || '').toLowerCase();
