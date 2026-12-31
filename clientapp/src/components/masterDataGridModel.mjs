export const safeOpenLabels=new Set(['sửa','chi tiết','chi tiết & duyệt','xem','xem chi tiết','sửa biểu mẫu','chỉnh sửa','edit','view','details'])
export function safeOpenIndex(actions){
 const matches=actions.map((a,i)=>({a,i})).filter(({a})=>a&&a.kind==='button'&&!a.disabled&&safeOpenLabels.has(String(a.label||'').trim().toLocaleLowerCase('vi-VN')));
 return matches.length===1?matches[0].i:-1
}
export function knownPage(page,pageSize,totalCount,shown){
 if(!Number.isSafeInteger(page)||page<1||![15,25,50].includes(pageSize)||!Number.isSafeInteger(totalCount)||totalCount<0||!Number.isSafeInteger(shown)||shown<0||shown>pageSize||shown>totalCount)return null;
 const pages=Math.max(1,Math.ceil(totalCount/pageSize));
 if(page>pages)return null;
 return {page,pages,totalCount,shown,hasPrevious:page>1,hasNext:page<pages}
}
// Explicit recovery keeps legacy back navigation usable when a delete or filter shrinks the last page.
export function previousPage(page,pageSize,totalCount){
 if(!Number.isSafeInteger(page)||page<=1)return null;
 if(![15,25,50].includes(pageSize)||!Number.isSafeInteger(totalCount)||totalCount<0)return page-1;
 return Math.min(page-1,Math.max(1,Math.ceil(totalCount/pageSize)));
}
export const rowCanAdapt=(cellKinds,columns)=>Array.isArray(cellKinds)&&Array.isArray(columns)&&cellKinds.length===columns.length&&cellKinds.every(c=>c&&c.type==='td'&&(c.colSpan==null||c.colSpan===1)&&(c.rowSpan==null||c.rowSpan===1));
