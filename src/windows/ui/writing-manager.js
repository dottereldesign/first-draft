'use strict';
(function(){
 const dialog=$('writingManager');
 const list=$('writingChoices');
 const search=$('manageSearch');
 const blanks=$('blankWritings');
 const remove=$('deleteWritings');
 const selected=new Set();
 let shown=[];
 let busy=false;

 function updateCount(){
  const hidden=selected.size-shown.filter(n=>selected.has(n.id)).length;
  $('writingSelectionCount').textContent=selected.size+' selected'+(hidden?' ('+hidden+' outside search)':'');
  $('pickAllWritings').textContent='Select all ('+shown.length+')';
  $('pickAllWritings').disabled=!shown.length;
  $('clearWritings').disabled=!selected.size;
  remove.disabled=busy || !selected.size;
 }

 function renderChoices(){
  const query=search.value.trim().toLowerCase();
  shown=state.writings.filter(n=>(!blanks.checked || !n.text.trim()) &&
   (writingLabel(n)+' '+n.text).toLowerCase().includes(query));
  list.replaceChildren();
  for(const note of shown){
   const row=el('label','writingChoice');
   const check=el('input');
   check.type='checkbox';
   check.checked=selected.has(note.id);
   check.onchange=()=>{
    if(check.checked)selected.add(note.id);
    else selected.delete(note.id);
    updateCount();
   };
   const copy=el('span');
   copy.append(el('strong',null,writingLabel(note)),el('small',null,note.text.trim().split('\n')[0] || 'Blank lyrics'));
   const date=new Date(note.updated).toLocaleDateString();
   const linked=linkedForWriting(note.id).length;
   row.append(check,copy,el('small',null,linked?linked+' linked · '+date:date));
   list.append(row);
  }
  if(!shown.length)list.append(el('p','muted','No matching writings.'));
  updateCount();
 }

 $('manageWritings').onclick=async()=>{
  try{await flushWriting();}catch{return;}
  selected.clear();
  search.value=$('writingSearch').value;
  blanks.checked=false;
  renderChoices();
  dialog.showModal();
  list.scrollTop=0;
 };
 search.oninput=renderChoices;
 blanks.onchange=renderChoices;
 $('pickAllWritings').onclick=()=>{
  for(const note of shown)selected.add(note.id);
  renderChoices();
 };
 $('clearWritings').onclick=()=>{selected.clear();renderChoices();};
 remove.onclick=async()=>{
  if(busy || !selected.size)return;
  const ids=[...selected];
  const hidden=ids.length-shown.filter(n=>selected.has(n.id)).length;
  const scope=hidden?' ('+hidden+' outside the current search)':'';
  if(!confirm('Delete '+ids.length+' writing'+(ids.length===1?'':'s')+scope+' and their revision history? Linked recordings will be kept. You can undo this batch during this session.'))return;
  busy=true;
  updateCount();
  try{
   await request('deleteWritings',{ids});
   dialog.close();
   toast('Deleted '+ids.length+' · Use Undo delete to restore.');
  }catch(error){toast(error.message,true);}
  finally{busy=false;updateCount();}
 };
 $('undoWritingDelete').onclick=async()=>{
  try{
   await flushWriting();
   await request('undoWritingDelete');
   toast('Writings restored.');
  }catch(error){toast(error.message,true);}
 };
})();
