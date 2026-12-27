import {EditorState,EditorSelection,StateEffect,StateField,Annotation,RangeSet} from '@codemirror/state';
import {EditorView,Decoration,WidgetType,GutterMarker,gutter,keymap,drawSelection,highlightActiveLine,placeholder} from '@codemirror/view';
import {defaultKeymap} from '@codemirror/commands';
import {foldGutter,foldService,foldCode} from '@codemirror/language';

const setDetails=StateEffect.define(),setExpanded=StateEffect.define(),externalChange=Annotation.define();
const editorByView=new WeakMap(),editorByElement=new WeakMap();
const ownerFrom=element=>editorByElement.get(element?.closest?.('.cm-editor'));

function lineMeta(state,index){return state.field(writingField,false)?.details[index]??{};}
function sectionAt(state,index){return window.WritingDocument.parseSection(state.doc.line(index+1).text);}

class LyricGutterMarker extends GutterMarker {
 constructor(index,meta,section,hasText=true){super();this.index=index;this.meta=meta;this.section=section;this.hasText=hasText;}
 eq(other){return other.index===this.index&&other.meta?.syllables===this.meta?.syllables&&other.meta?.finished===this.meta?.finished&&other.meta?.attached===this.meta?.attached&&other.meta?.favourite===this.meta?.favourite&&other.hasText===this.hasText&&!!other.section===!!this.section;}
 toDOM(){
  const row=document.createElement('span');row.className='writerGutterRow';
  const count=document.createElement('button');count.className='writerSyllables';count.dataset.action='syllables';count.title=this.section?'Section':this.hasText?(this.meta.syllables?'Syllable target: '+this.meta.syllables:'Set syllable target'):'';count.textContent=this.section?'':this.hasText?(this.meta.syllables??'S'):'';count.disabled=!!this.section||!this.hasText;
  row.append(count);return row;
 }
}

class AlternativeWidget extends WidgetType {
 constructor(index,id,alternatives,expanded){super();this.index=index;this.id=id;this.alternatives=alternatives;this.expanded=expanded;}
 eq(other){return other.id===this.id&&other.expanded===this.expanded&&JSON.stringify(other.alternatives)===JSON.stringify(this.alternatives);}
 toDOM(){
  const box=document.createElement('div');box.className='alternativeStack'+(this.expanded?' expanded':'');
  const summary=document.createElement('button');summary.className='alternativeSummary';summary.textContent=`└ ${this.alternatives.length} alternative${this.alternatives.length===1?'':'s'}`;summary.onclick=e=>ownerFrom(e.currentTarget)?.toggleAlternatives(this.id);
  box.append(summary);
  if(this.expanded){
   const list=document.createElement('div');list.className='alternativeList';
   this.alternatives.forEach((text,index)=>{
    const row=document.createElement('div');row.className='alternativeRow';
    row.oncontextmenu=e=>ownerFrom(e.currentTarget)?.alternativeMenu(e,text);
    const choose=document.createElement('button');choose.textContent=text;choose.title='Use this line · Right-click to save to Stash';
    choose.onclick=e=>ownerFrom(e.currentTarget)?.callbacks.onLineAction?.('alternative-promote',{line:this.index,alternative:index});
    const remove=document.createElement('button');remove.className='alternativeRemove';remove.textContent='×';remove.title='Remove alternative';
    remove.onclick=e=>ownerFrom(e.currentTarget)?.callbacks.onLineAction?.('alternative-delete',{line:this.index,alternative:index});
    row.append(choose,remove);list.append(row);
   });
   const form=document.createElement('form');form.className='alternativeForm';const input=document.createElement('input');input.placeholder='Write another version…';input.maxLength=500;const add=document.createElement('button');add.textContent='Add';add.type='submit';form.onsubmit=e=>{e.preventDefault();const text=input.value.trim(),owner=ownerFrom(e.currentTarget);if(text){owner?.callbacks.onLineAction?.('alternative-add',{line:this.index,text});input.value='';}};form.append(input,add);list.append(form);box.append(list);
  }
  return box;
 }
 ignoreEvent(){return true;}
}

class SectionEndWidget extends WidgetType {
 constructor(index,section){super();this.index=index;this.section=section;}
 eq(other){return other.index===this.index&&other.section?.title===this.section.title&&other.section?.bars===this.section.bars;}
 toDOM(){const span=document.createElement('span');span.className='sectionLineTail';span.textContent=(this.section.bars??'—')+' bars';return span;}
 ignoreEvent(){return true;}
}

function build(state,details,expanded){
 const decorations=[],markers=[];
 for(let number=1;number<=state.doc.lines;number++){
  const line=state.doc.line(number),index=number-1,meta=details[index]??{},section=window.WritingDocument.parseSection(line.text);
  markers.push(new LyricGutterMarker(index,meta,section,line.text.trim().length>0).range(line.from));
  if(section){decorations.push(Decoration.line({class:'cm-sectionLine'}).range(line.from));const bars=line.text.match(/\s*\[\d+\s*bars?\]\s*$/i);if(bars)decorations.push(Decoration.replace({}).range(line.to-bars[0].length,line.to));decorations.push(Decoration.widget({widget:new SectionEndWidget(index,section),side:1}).range(line.to));continue;}
  if(meta.finished)decorations.push(Decoration.line({class:'cm-finishedLine'}).range(line.from));
  if(meta.rhymeGroup){const word=window.WritingDocument.endWord(line.text);if(word){const start=line.text.lastIndexOf(word);decorations.push(Decoration.mark({class:'cm-rhyme cm-rhyme-'+meta.rhymeGroup,'data-rhyme':meta.rhymeGroup}).range(line.from+start,line.from+start+word.length));}}
  const alternatives=meta.alternatives??[];if(alternatives.length)decorations.push(Decoration.widget({widget:new AlternativeWidget(index,meta.id,alternatives,expanded===meta.id),block:true,side:1}).range(line.to));
 }
 return {details,expanded,decorations:Decoration.set(decorations,true),gutters:RangeSet.of(markers,true)};
}

const writingField=StateField.define({
 create(state){return build(state,[],null);},
 update(value,transaction){let details=value.details,expanded=value.expanded,changed=transaction.docChanged;for(const effect of transaction.effects){if(effect.is(setDetails)){details=effect.value;changed=true;}if(effect.is(setExpanded)){expanded=effect.value;changed=true;}}return changed?build(transaction.state,details,expanded):value;},
 provide:field=>EditorView.decorations.from(field,value=>value.decorations)
});

const lyricGutter=gutter({
 class:'cm-lyricGutter',markers:view=>view.state.field(writingField).gutters,initialSpacer:()=>new LyricGutterMarker(98,{syllables:20},null),
 domEventHandlers:{mousedown(view,line,event){const action=event.target.closest('[data-action]')?.dataset.action;if(!action)return false;event.preventDefault();const index=view.state.doc.lineAt(line.from).number-1;editorByView.get(view)?.callbacks.onGutterAction?.(action,{line:index,rect:event.target.getBoundingClientRect()});return true;}}
});

const sectionFolds=foldService.of((state,from)=>{
 const line=state.doc.lineAt(from);if(!window.WritingDocument.parseSection(line.text))return null;let number=line.number+1;while(number<=state.doc.lines&&!window.WritingDocument.parseSection(state.doc.line(number).text))number++;const to=number<=state.doc.lines?state.doc.line(number).from-1:state.doc.length;return to>line.to?{from:line.to,to}:null;
});

class MarginWritingEditor {
 constructor(parent,callbacks={}){
  this.parent=parent;this.callbacks=callbacks;this.hidden=document.getElementById('writingText');
  this.view=new EditorView({parent,extensions:[
   writingField,lyricGutter,foldGutter({openText:'⌄',closedText:'›'}),sectionFolds,
   drawSelection(),highlightActiveLine(),placeholder('Start with a line. Nothing has to be finished.'),
   keymap.of([{key:'Mod-z',run:()=>this.callbacks.onUndo?.()!==false},{key:'Mod-Shift-z',run:()=>this.callbacks.onRedo?.()!==false},{key:'Mod-y',run:()=>this.callbacks.onRedo?.()!==false},{key:'Enter',run:view=>this.expandSlash(view)},...defaultKeymap]),EditorView.lineWrapping,
   EditorView.updateListener.of(update=>{this.hidden.value=update.state.doc.toString();if(update.docChanged&&!update.transactions.some(t=>t.annotation(externalChange)))this.callbacks.onChange?.(this.hidden.value,update);if(update.selectionSet||update.docChanged){this.reportLine();const selection=update.state.selection.main;this.callbacks.onSelection?.({start:selection.from,end:selection.to,text:update.state.sliceDoc(selection.from,selection.to)});}}),
   EditorView.domEventHandlers({
    mousedown:event=>event.button===2&&!event.target.closest('input,button,textarea,.alternativeStack'),
    contextmenu:(event,view)=>this.contextmenu(event,view),
    mousemove:(event,view)=>{const pos=view.posAtCoords({x:event.clientX,y:event.clientY});if(pos!=null)this.reportLine(view.state.doc.lineAt(pos).number-1);return false;},
    mouseleave:()=>{setTimeout(()=>{if(!document.querySelector('#lineActions:hover'))this.callbacks.onHoverLine?.(null);},80);return false;}
   }),
   EditorView.theme({'&':{height:'100%'},'.cm-scroller':{overflow:'auto'},'.cm-content':{minHeight:'100%',padding:'24px 34px 120px'}})
  ]});
  editorByView.set(this.view,this);editorByElement.set(this.view.dom,this);this.hidden.value='';
 }
 setNote(note){
  const text=String(note?.text??''),details=window.WritingDocument.normalizeMeta(text,note?.lines??[]),current=this.view.state.doc.toString(),effects=[setDetails.of(details)];
  const spec={effects,annotations:externalChange.of(true)};if(current!==text){spec.changes={from:0,to:this.view.state.doc.length,insert:text};spec.selection=EditorSelection.cursor(Math.min(text.length,this.view.state.selection.main.head));}
  this.view.dispatch(spec);this.hidden.value=text;this.noteId=note?.id??null;
 }
 getValue(){return this.view.state.doc.toString();}
 getSelection(){const s=this.view.state.selection.main;return {start:s.from,end:s.to,text:this.view.state.sliceDoc(s.from,s.to)};}
 setSelection(start,end=start){this.view.dispatch({selection:EditorSelection.range(Math.max(0,start),Math.min(this.view.state.doc.length,end)),scrollIntoView:true});}
 replaceSelection(text){const selection=this.view.state.selection.main;this.view.dispatch({changes:{from:selection.from,to:selection.to,insert:text},selection:EditorSelection.cursor(selection.from+text.length),scrollIntoView:true});this.view.focus();}
 focus(){this.view.focus();}
 currentLine(){return this.view.state.doc.lineAt(this.view.state.selection.main.head).number-1;}
 setCursorLine(index){const line=this.view.state.doc.line(Math.max(1,Math.min(this.view.state.doc.lines,index+1)));this.view.dispatch({selection:EditorSelection.cursor(line.from),scrollIntoView:true});this.view.focus();}
 toggleFold(index){const line=this.view.state.doc.line(Math.max(1,Math.min(this.view.state.doc.lines,index+1)));this.view.dispatch({selection:EditorSelection.cursor(line.from)});return foldCode(this.view);}
 toggleAlternatives(id){const field=this.view.state.field(writingField);this.view.dispatch({effects:setExpanded.of(field.expanded===id?null:id)});}
 expandSlash(view){
  const line=view.state.doc.lineAt(view.state.selection.main.head),replacement=window.WritingDocument.slash(line.text,view.state.doc.toString());if(!replacement)return false;
  view.dispatch({changes:{from:line.from,to:line.to,insert:replacement+'\n'},selection:EditorSelection.cursor(line.from+replacement.length+1),scrollIntoView:true});return true;
 }
 alternativeMenu(event,altText){
  event.preventDefault();
  this.callbacks.onWord?.({altText,word:'',range:this.getSelection(),x:event.clientX,y:event.clientY});
 }
 contextmenu(event,view){
  if(event.target.closest('input,button,textarea,.alternativeStack'))return false;
  const pos=view.posAtCoords({x:event.clientX,y:event.clientY})??view.state.selection.main.head;
  const line=view.state.doc.lineAt(pos),relative=pos-line.from;
  const words=[...line.text.matchAll(/[\p{L}\p{M}]+(?:['’\-][\p{L}\p{M}]+)*/gu)];
  const word=words.find(x=>relative>=x.index&&relative<=x.index+x[0].length);
  const range=this.getSelection();
  if(!line.text.trim()&&!range.text.trim())return false;
  // Keep the user's passage (also used for the next take) intact. Rhymes
  // receive the clicked word coordinates independently of that selection.
  const start=word?line.from+word.index:pos;
  event.preventDefault();
  this.callbacks.onWord?.({word:word?.[0]??'',start,end:start+(word?.[0].length??0),
   line:line.number-1,range,pos,x:event.clientX,y:event.clientY});
  return true;
 }
 reportLine(index=this.currentLine()){
  const line=this.view.state.doc.line(Math.max(1,Math.min(this.view.state.doc.lines,index+1))),coords=this.view.coordsAtPos(line.from);if(!coords)return;this.callbacks.onHoverLine?.({line:index,left:coords.left,right:coords.right,top:coords.top,bottom:coords.bottom,section:!!window.WritingDocument.parseSection(line.text),text:line.text});
 }
 destroy(){editorByView.delete(this.view);editorByElement.delete(this.view.dom);this.view.destroy();}
}

window.MarginWritingEditor=MarginWritingEditor;
