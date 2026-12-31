import React,{useId} from 'react';
import { Plus, Search, ChevronLeft, ChevronRight } from 'lucide-react';
import {safeOpenIndex,knownPage,previousPage,rowCanAdapt} from './masterDataGridModel.mjs';
import './master-data-grid-v2.css';

export default function MasterDataGrid({
  title, subtitle, q, onSearchChange, searchPlaceholder='Tìm kiếm mã, tên...',
  page=1,pageSize=15,totalCount=0,onPageChange,onPageSizeChange,onCreate,lockReason,
  createLabel='Thêm mới',onExportExcel,onExportPdf,extraFilters,columns=[],rows=[],renderRow,
  emptyText='Không có bản ghi phù hợp.'
}){
 const id=useId(),stats=knownPage(page,pageSize,totalCount,rows.length),backPage=previousPage(page,pageSize,totalCount);
 const elements=rows.map((row,index)=>renderRow(row,index));
 const adapt=elements.every(tr=>React.isValidElement(tr)&&tr.type==='tr'&&rowCanAdapt(React.Children.toArray(tr.props.children).map(td=>React.isValidElement(td)?{type:td.type,colSpan:td.props.colSpan,rowSpan:td.props.rowSpan}:null),columns));
 const adapted=adapt?elements.map(tr=>React.cloneElement(tr,{role:'row'},React.Children.toArray(tr.props.children).map((cell,i)=>React.cloneElement(cell,{key:cell.key||i,role:'cell',headers:id+'-col-'+i,'data-label':columns[i].label,className:[cell.props.className,i===0?'mf-grid-identity':'',/thao tác/i.test(columns[i].label)?'mf-grid-actions':''].filter(Boolean).join(' ')})))):elements;
 const doubleOpen=e=>{
  if(e.target.closest('button,a,input,select,textarea,[role="button"]'))return;
  const tr=e.target.closest('tr');if(!tr||tr.getAttribute('data-no-row-detail')==='true')return;
  const buttons=[...tr.querySelectorAll('button')];
  const index=safeOpenIndex(buttons.map(b=>({kind:'button',label:(b.textContent||'').trim()||b.getAttribute('aria-label')||b.title,disabled:b.disabled||b.getAttribute('aria-disabled')==='true'})));
  if(index>=0)buttons[index].click();
 };
 return <section className="mf-grid-v2" aria-labelledby={id+'-title'}>
  <header className="mf-grid-head"><div className="mf-grid-heading"><div className="mf-grid-kicker">MINIFORM · KHÔNG GIAN TÁC NGHIỆP</div><h2 id={id+'-title'}>{title}</h2>{subtitle&&<p>{subtitle}</p>}</div><div className="mf-grid-head-actions">{lockReason&&<span className="mf-grid-pill" role="note">{lockReason}</span>}{onCreate&&!lockReason&&<button type="button" className="btn mf-grid-create" onClick={onCreate}><Plus size={18}/>{createLabel}</button>}</div></header>
  <div className="mf-grid-toolbar"><label className="mf-grid-search"><span className="mf-grid-label">Tìm kiếm</span><div><Search size={16} aria-hidden="true"/><input value={q??''} onChange={e=>onSearchChange?.(e.target.value)} placeholder={searchPlaceholder}/></div></label>{extraFilters&&<div className="mf-grid-filters" role="group" aria-label="Bộ lọc và thao tác">{extraFilters}</div>}<div className="mf-grid-summary" aria-live="polite"><span>Đang hiển thị</span><strong>{stats?stats.shown:'—'} / {stats?stats.totalCount:'—'}</strong></div></div>
  <div className={'mf-grid-scroll'+(adapt?' mf-grid-adapt':'')} role="region" aria-label={title+' · bảng dữ liệu'} tabIndex={0}>
   <table className="mf-grid-table" role="table" aria-labelledby={id+'-title'}><thead role="rowgroup"><tr role="row">{columns.map((c,i)=><th key={i} id={id+'-col-'+i} role="columnheader" scope="col" style={c.align==='right'?{textAlign:'right'}:undefined}>{c.label}</th>)}</tr></thead><tbody role="rowgroup" onDoubleClick={doubleOpen}>{!rows.length?<tr className="mf-grid-empty"><td colSpan={Math.max(1,columns.length)}>{emptyText}</td></tr>:adapted}</tbody></table>
  </div>
  <footer className="mf-grid-footer"><div className="mf-grid-pager-info"><label>Hiển thị <select value={pageSize} onChange={e=>onPageSizeChange?.(Number(e.target.value))}>{[15,25,50].map(n=><option key={n} value={n}>{n} dòng</option>)}</select></label><span className="mf-grid-pages">Trang <strong>{stats?stats.page:'—'}</strong> / {stats?stats.pages:'—'}</span></div><div className="mf-grid-pager"><button type="button" className="btn ghost" disabled={backPage===null} onClick={()=>{if(backPage!==null)onPageChange?.(backPage)}}><ChevronLeft size={16}/> {stats||backPage===null?'Trước':'Về trang '+backPage}</button><button type="button" className="btn ghost" disabled={!stats?.hasNext} onClick={()=>onPageChange?.(page+1)}>Sau <ChevronRight size={16}/></button></div></footer>
 </section>
}
