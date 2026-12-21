/*
Print Studio 5.7.0, offline Edge build. Only the resulting HTML is needed at runtime.
This rebuilds the compatibility variant from the original file, never from a generated copy.
Use Node 24 in a clean scratch directory with this script. From the repository, first extract
the unmodified HTML with git show c81989630955668274fc3789193eb75c773711b8:studio/Cards-Duplex-A4.html > base.html
(use a byte-preserving shell). In the scratch directory run
npm install --no-save --ignore-scripts esbuild@0.25.12 acorn@8.15.0 text-encoding@0.7.0 core-js@3.49.0 pako@2.1.0 intersection-observer@0.12.2 web-streams-polyfill@3.3.3 path2d@0.3.5 dialog-polyfill@0.5.6 resize-observer-polyfill@1.5.1 postcss@8.5.6 regexpu-core@6.4.0 pdfjs-dist@5.7.284
node build-edge.cjs
Review the generated file and run tests/edge_offline.py, tests/editor.py, tests/PrintPicker.py and tests/workspace.py before distribution.
*/
'use strict';
const parts = {
'shared.js':String.raw`// Missing language and worker APIs. Do not replace a browser's native implementation.
if(typeof globalThis==='undefined')self.globalThis=self;
if(!self.TextEncoder||!self.TextDecoder){
 const codec=require('text-encoding');
 if(!self.TextEncoder)self.TextEncoder=codec.TextEncoder;
 if(!self.TextDecoder)self.TextDecoder=codec.TextDecoder;
}
if(!self.queueMicrotask)self.queueMicrotask=callback=>Promise.resolve().then(callback);
if(!self.AbortController){
  class LocalSignal{
    constructor(){this.aborted=false;this.listeners=new Set()}
    addEventListener(k,f){if(k==='abort')this.listeners.add(f)}
    removeEventListener(k,f){if(k==='abort')this.listeners.delete(f)}
    throwIfAborted(){if(this.aborted)throw this.reason}
  }
  self.AbortSignal=LocalSignal;
  self.AbortController=class{
    constructor(){this.signal=new LocalSignal()}
    abort(reason){let s=this.signal;if(s.aborted)return;s.aborted=true;s.reason=reason||new Error('Aborted');
      s.listeners.forEach(f=>f.call(s,{type:'abort',target:s}));s.listeners.clear()}
  }
}
if(!self.AbortSignal&&self.AbortController)self.AbortSignal=(new AbortController).signal.constructor;
if(/Edge\/1[2-8]\./.test(self.navigator.userAgent)||!self.ReadableStream||!self.ReadableStream.prototype.getReader)self.ReadableStream=require('web-streams-polyfill/ponyfill').ReadableStream;
require('core-js/modules/es.symbol.async-iterator');
require('core-js/modules/es.array.at');
require('core-js/modules/es.array.flat');
require('core-js/modules/es.array.flat-map');
require('core-js/modules/es.array.find-last');
require('core-js/modules/es.array.find-last-index');
require('core-js/modules/es.string.at-alternative');
require('core-js/modules/es.string.trim-start');
require('core-js/modules/es.string.trim-end');
require('core-js/modules/es.typed-array.at');
require('core-js/modules/es.string.replace-all');
require('core-js/modules/es.string.match-all');
require('core-js/modules/es.object.from-entries');
require('core-js/modules/es.object.has-own');
require('core-js/modules/es.promise.all-settled');
require('core-js/modules/es.promise.finally');
require('core-js/modules/web.dom-collections.iterator');
require('core-js/modules/web.dom-collections.for-each');
if(Symbol.asyncIterator&&!ReadableStream.prototype[Symbol.asyncIterator]){
 Object.defineProperty(ReadableStream.prototype,Symbol.asyncIterator,{configurable:true,writable:true,value:function(){
    const reader=this.getReader();
    let done=false;
    function finish(){if(!done){done=true;reader.releaseLock()}}
    return {async next(){if(done)return {done:true};try{const item=await reader.read();if(item.done)finish();return item}catch(e){finish();throw e}},
      async return(value){try{if(!done)await reader.cancel(value)}finally{finish()}return {value,done:true}},
      [Symbol.asyncIterator](){return this}}
 }})
}
// Install buffer transfer before the main-thread clone helper to avoid double transfer.
require('core-js/modules/es.array-buffer.transfer');
require('core-js/modules/es.array-buffer.transfer-to-fixed-length');
// Supply the URL parser in older WebViews before PDF.js tests URLSearchParams.
require('core-js/modules/web.dom-exception.constructor');
if(!self.URLSearchParams)require('core-js/modules/web.url');
require('core-js/modules/es.object.entries');
require('core-js/modules/es.object.values');
require('core-js/modules/es.string.pad-start');
require('core-js/modules/es.string.pad-end');
`,
'screen.js':String.raw`if (typeof window.structuredClone!=="function")require("core-js/modules/web.structured-clone");
// Native feature checks also cover embedded or offline installations with a mix of API versions.
const define=(obj,key,value)=>{if(!obj[key])Object.defineProperty(obj,key,{value,configurable:true,writable:true})};
function readBlob(blob,text){return new Promise((resolve,reject)=>{
 const fr=new FileReader();fr.onload=()=>resolve(fr.result);fr.onerror=()=>reject(fr.error);
 if(text)fr.readAsText(blob);else fr.readAsArrayBuffer(blob)
})}
// EdgeHTML has a synchronous PNG export. Match toBlob's asynchronous callback.
define(HTMLCanvasElement.prototype,'toBlob',function(callback,type,quality){
 let blob=null;
 if(this.width&&this.height){
   if(this.msToBlob&&(!type||type==='image/png'))blob=this.msToBlob();
   else{
     const data=this.toDataURL(type,quality),encoded=atob(data.slice(data.indexOf(',')+1));
     const a=new Uint8Array(encoded.length);
     for(let i=0;i<a.length;i++)a[i]=encoded.charCodeAt(i);
     blob=new Blob([a],{type:data.slice(5,data.indexOf(';'))})
   }
 }
 setTimeout(()=>callback(blob),0)
});
define(Blob.prototype,'arrayBuffer',function(){return readBlob(this,false)});
define(Blob.prototype,'text',function(){return readBlob(this,true)});
define(HTMLImageElement.prototype,'decode',function(){return new Promise((resolve,reject)=>{
 if(this.complete){if(this.naturalWidth)resolve();else reject(Error('Image decode failed'));return}
 this.addEventListener('load',resolve,{once:true});this.addEventListener('error',reject,{once:true})
})});
define(window,'createImageBitmap',async blob=>{
 const img=new Image(),url=URL.createObjectURL(blob);
 try{img.src=url;await img.decode();img.close=()=>URL.revokeObjectURL(url);return img}
 catch(e){URL.revokeObjectURL(url);throw e}
});
for(const type of [Element,DocumentFragment]){
 define(type.prototype,'append',function(...nodes){for(const n of nodes)this.appendChild(n instanceof Node?n:document.createTextNode(String(n)))});
 define(type.prototype,'replaceChildren',function(...nodes){
   const frag=document.createDocumentFragment();frag.append(...nodes);
   while(this.firstChild)this.removeChild(this.firstChild);
   this.appendChild(frag)
 });
}
define(Element.prototype,'scrollTo',function(x,y){this.scrollLeft=x;this.scrollTop=y});
define(Element.prototype,'toggleAttribute',function(k,force){
 const set=force===undefined?!this.hasAttribute(k):!!force;
 if(set)this.setAttribute(k,'');else this.removeAttribute(k);return set
});
if(!window.ResizeObserver)window.ResizeObserver=require('resize-observer-polyfill').default||require('resize-observer-polyfill');
if(!window.IntersectionObserver)require('intersection-observer');
if(!document.createElement('dialog').showModal){
 document.documentElement.classList.add('legacy-dialog');
 const d=require('dialog-polyfill');
 document.querySelectorAll('dialog').forEach(el=>{
   (d.default||d).registerDialog(el);
   for(const k of ['close','cancel'])if(!('on'+k in el))el.addEventListener(k,e=>{if(el['on'+k])el['on'+k](e)})
 })
}
const sample=document.createElement('div');
sample.style.cssText='display:flex;position:absolute;top:-1000px;visibility:hidden;flex-direction:column;row-gap:1px';
sample.append(document.createElement('div'),document.createElement('div'));document.body.appendChild(sample);
if(sample.scrollHeight!==1)document.documentElement.classList.add('legacy-spacing');
sample.parentNode.removeChild(sample);
if(!window.Path2D||typeof window.Path2D.prototype.addPath!=='function'){const path=require('path2d');window.Path2D=path.Path2D;path.applyPath2DToCanvasRenderingContext(CanvasRenderingContext2D)}
if(!window.DOMMatrix){
 window.DOMMatrix=class {
   constructor(m=[1,0,0,1,0,0]){this.assign(m)}
   assign(m){[this.a,this.b,this.c,this.d,this.e,this.f]=m;return this}
   parts(){return [this.a,this.b,this.c,this.d,this.e,this.f]}
   multiplySelf(t){
     const [a,b,c,d,e,f]=this.parts();
     return this.assign([a*t.a+c*t.b,b*t.a+d*t.b,a*t.c+c*t.d,b*t.c+d*t.d,a*t.e+c*t.f+e,b*t.e+d*t.f+f])
   }
   multiply(t){return new DOMMatrix(this.parts()).multiplySelf(t)}
   preMultiplySelf(t){return this.assign(new DOMMatrix([t.a,t.b,t.c,t.d,t.e,t.f]).multiplySelf(this).parts())}
   translate(x=0,y=0){return this.multiply(new DOMMatrix([1,0,0,1,x,y]))}
   scale(x,y=x){return this.multiply(new DOMMatrix([x,0,0,y,0,0]))}
   inverse(){return new DOMMatrix(this.parts()).invertSelf()}
   invertSelf(){const [a,b,c,d,e,f]=this.parts(),k=a*d-b*c;
     return this.assign([d/k,-b/k,-c/k,a/k,(c*f-d*e)/k,(b*e-a*f)/k])}
   transformPoint(p){return {x:p.x*this.a+p.y*this.c+this.e,y:p.x*this.b+p.y*this.d+this.f}}
 };
}
// PDF.js adds transformed glyph outlines and clipping paths. The path shim
// normally ignores addPath's second argument. Replay PDF segments with the matrix.
if(window.Path2D.prototype.buildPathInCanvas){
 const add=Path2D.prototype.addPath;
 Path2D.prototype.addPath=function(path,m){
   if(!m)return add.call(this,path);
   const target=new Path2D(),sink={beginPath(){},closePath(){target.closePath()}};
   for(const key of ['moveTo','lineTo','bezierCurveTo','quadraticCurveTo']){
     sink[key]=function(...xy){
       for(let i=0;i<xy.length;i+=2){
         const x=xy[i],y=xy[i+1];
         xy[i]=x*m.a+y*m.c+m.e;xy[i+1]=x*m.b+y*m.d+m.f
       }
       target[key](...xy)
     }
   }
   sink.rect=function(x,y,w,h){
     sink.moveTo(x,y);sink.lineTo(x+w,y);sink.lineTo(x+w,y+h);sink.lineTo(x,y+h);sink.closePath()
   };
   path.buildPathInCanvas(sink);add.call(this,target)
 }
}
const proto=CanvasRenderingContext2D.prototype;
if(!proto.getTransform){
 const transforms=new WeakMap();
 function get(ctx){if(!transforms.has(ctx))transforms.set(ctx,{current:new DOMMatrix(),stack:[]});return transforms.get(ctx)}
 function wrap(k,track){
  const old=proto[k];proto[k]=function(...args){track(get(this),args);if(old)return old.apply(this,args)}
 }
 proto.getTransform=function(){const t=get(this).current;return new DOMMatrix([t.a,t.b,t.c,t.d,t.e,t.f])};
 wrap('transform',(t,a)=>t.current=t.current.multiply(new DOMMatrix(a)));
 wrap('scale',(t,a)=>t.current=t.current.scale(a[0],a[1]));
 wrap('translate',(t,a)=>t.current=t.current.translate(a[0],a[1]));
 wrap('rotate',(t,[x])=>{const s=Math.sin(x),c=Math.cos(x);t.current=t.current.multiply(new DOMMatrix([c,s,-s,c,0,0]))});
 wrap('save',t=>t.stack.push(t.current));wrap('restore',t=>{if(t.stack.length)t.current=t.stack.pop()});
 wrap('setTransform',(t,a)=>{if(a.length===1){let m=a[0];a.splice(0,1,m.a,m.b,m.c,m.d,m.e,m.f)}else if(!a.length)a.push(1,0,0,1,0,0);t.current=new DOMMatrix(a)});
 proto.resetTransform=function(){this.setTransform(1,0,0,1,0,0)};
 for(const key of ['width','height']){
   const d=Object.getOwnPropertyDescriptor(HTMLCanvasElement.prototype,key);
   if(d&&d.configurable&&d.set)Object.defineProperty(HTMLCanvasElement.prototype,key,{...d,set(v){
     d.set.call(this,v);const ctx=this.getContext('2d');if(ctx)transforms.delete(ctx)
   }})
 }
}
// Native keyboard focus and expand/collapse for the three disclosure panels.
if(!('open' in document.createElement('details'))){
 document.querySelectorAll('details').forEach(box=>{
   const head=box.querySelector('summary');
   if(!head)return;
   head.setAttribute('role','button');head.tabIndex=0;
   Object.defineProperty(box,'open',{get(){return this.hasAttribute('open')},set(value){
     this.toggleAttribute('open',!!value);head.setAttribute('aria-expanded',String(!!value))
   }});
   box.open=box.open;
   head.onclick=()=>{box.open=!box.open};
   head.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();head.click()}}
 })
}
// Mirror the states used by the preview toolbar and mobile layout in old engines.
if(!window.CSS||!CSS.supports||!CSS.supports('selector(:has(*))')){
 document.documentElement.setAttribute('data-old-layout','');
 for(const id of ['views','badge','pick','previewContext','lensFrame','loaded','skipProblem','auditResults']){
   const item=document.getElementById(id);
   if(!item)continue;
   const update=()=>document.documentElement.toggleAttribute('data-shown-'+id.toLowerCase(),!item.hidden);
   new MutationObserver(update).observe(item,{attributes:true,attributeFilter:['hidden']});
   update()
 }
}
`,
'renderer.js':String.raw`// Embedded assets are trusted build inputs. Office data is handled separately with strict limits.
async function inflate(encoded){
 const bytes=raw(encoded);
 if(typeof DecompressionStream==='function'&&Blob.prototype.stream){
   const stream=new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip'));
   return new Uint8Array(await new Response(stream).arrayBuffer());
 }
 return offlineZ.ungzip(bytes)
}
async function unpackOffice(encoded,out){
 // Keep size and cancellation checks for both paths, even if the ZIP directory lies.
 const result=new Uint8Array(out);let offset=0;
 function write(value){active();check(offset+value.length<=out,readLimit);result.set(value,offset);offset+=value.length}
 let decoder=null;
 try{if(Blob.prototype.stream&&typeof DecompressionStream==='function')decoder=new DecompressionStream('deflate-raw')}catch(unsupported){}
 if(decoder){
   const stream=new Blob([encoded]).stream().pipeThrough(decoder).getReader();
   try{for(;;){
     const {value,done}=await stream.read();if(done)break;
     write(value)
   }}finally{await stream.cancel().catch(()=>{})}
 }else{
   const z=new offlineZ.Inflate({raw:true,chunkSize:32768});
   z.onData=write;
   for(let pos=0;pos<encoded.length;pos+=32768){
     active();const end=Math.min(pos+32768,encoded.length);
     check(z.push(encoded.subarray(pos,end),end===encoded.length)&&!z.err,readLimit);
     if(end<encoded.length){check(!z.ended,readLimit);await tick()}
   }
   check(z.ended&&!z.err,readLimit)
 }
 check(offset===out,readLimit);return result
}
class OfflineAssets{
 async fetch({filename}){
   if(!Object.hasOwn(packed,filename))throw Error('Missing PDF resource');
   return inflate(packed[filename]);
 }
}
let libAsync;
async function renderer(){
 if(!libAsync)libAsync=(async()=>{
   // Both PDF.js pairs come from the same build. Only decompress the selected pair.
   const nativePair=__NATIVE__;
   const compatiblePair=__COMPAT__;
   async function loadScript(src,asModule){
     return new Promise((resolve,reject)=>{
       const tag=document.createElement('script');
       if(asModule)tag.type='module';
       tag.src=src;
       tag.onload=()=>{tag.remove();resolve()};
       tag.onerror=()=>{tag.remove();reject(Error('Could not initialize embedded PDF.js'))};
       document.head.appendChild(tag)
     })
   }
   async function openPair(compat){
     const makeURL=async s=>URL.createObjectURL(new Blob([await inflate(s)],{type:'text/javascript'}));
     const [core,worker]=await Promise.all((compat?compatiblePair:nativePair).map(makeURL));
     try{
       await loadScript(core,!compat);
       const lib=window.pdfjsLib;
       if(!lib||!lib.getDocument||lib.version!==__VERSION__)throw Error('Embedded PDF.js did not initialize');
       if(compat)window.__studioWorkerFallback=async()=>{
         if(!window.pdfjsWorker)await loadScript(worker,false);
         return window.pdfjsWorker;
       };
       lib.GlobalWorkerOptions.workerSrc=worker;
       return lib;
     }catch(e){URL.revokeObjectURL(worker);throw e}
     finally{URL.revokeObjectURL(core)}
   }
   if(nativePdfSupport){try{return await openPair(false)}catch(error){console.warn('Using bundled classic PDF renderer')}}
   return openPair(true)
 })().catch(e=>{libAsync=null;throw e});
 return libAsync;
}
`,
'screen.css':String.raw`/* Only applied when the corresponding native layout feature is missing. */
.legacy-dialog dialog:not([open]){display:none!important}
.legacy-dialog dialog[open]{display:block;position:fixed;left:0;right:0;top:50%!important;transform:translateY(-50%);margin:0 auto;max-height:94vh;overflow:auto;background:#fff}
.legacy-dialog dialog+.backdrop, .legacy-dialog ._dialog_overlay{position:fixed;top:0;right:0;bottom:0;left:0}
.legacy-dialog dialog+.backdrop{background:rgba(13,32,42,.45)}
.legacy-spacing .quick>button+button,.legacy-spacing .output>*+*,.legacy-spacing .modalFoot>button+button,.legacy-spacing .brand>div+div{margin-right:6px}
.legacy-spacing .segmented>button+button,.legacy-spacing .nav>*+*,.legacy-spacing button>svg:first-child,.legacy-spacing button>i:first-child{margin-left:3px}
.legacy-spacing #sheets>figure+figure{margin-left:var(--gap,12px)}
.legacy-spacing #sheets.light>figure+figure{margin-left:0}
.legacy-spacing #settings>section+section{margin-top:7px}
@supports not (selector(:has(*))){
  .toolbar .toolHeading:empty{display:none}
  .toolbar .toolHeading{min-width:0}
  .toolbar .toolHeading h2{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
}
@supports not (aspect-ratio:1/1){
 #rail button{align-items:stretch}
 #rail .thumb{display:block;min-width:50px;width:100%;height:auto}
 #rail .thumb:before{content:"";display:block;padding-top:var(--thumb-height,141.42%)}
 #rail .thumb canvas{width:100%;height:100%}
}
.legacy-spacing .printEditBar>button+button{margin-right:5px}
.legacy-spacing .pressrow>button+button{margin-right:4px}
.legacy-spacing .zoom>button+button{margin-right:3px}
.legacy-spacing .toolbar .toolHeading>span{margin-right:7px}
.legacy-spacing #rail button{margin-bottom:6px}
.legacy-spacing .brand>svg,.legacy-spacing .brand>span{margin-left:7px}
.legacy-spacing .line>i+span,.legacy-spacing button>i+span{margin-right:3px}
.legacy-spacing #tabs button{padding-right:3px;padding-left:3px}
@media(max-width:1060px){.legacy-spacing .printEditBar>button+button{margin-right:2px}}
@supports not (display:grid){.legacy-dialog #settings{overflow-y:scroll}}
@supports not (position:sticky){.legacy-dialog .modalFoot{flex-shrink:0}}
@media print{.legacy-dialog dialog,.legacy-dialog .backdrop,.legacy-dialog ._dialog_overlay{display:none!important}}
.legacy-dialog details,.legacy-dialog summary{display:block}
.legacy-dialog details:not([open])>:not(summary){display:none}
.legacy-dialog summary{cursor:pointer}
`,
};
function decoders(version){
 const base='node_modules/pdfjs-dist/',dir=base+'wasm/';
 if(JSON.parse(f.readFileSync(base+'package.json','utf8')).version!==version)throw Error('Wrong decoder version');
 const codes=['jbig2','openjpeg'].map((name,i)=>{
   const source=f.readFileSync(dir+name+'_nowasm_fallback.js','utf8');
   const code=es.transformSync(source,{format:'iife',globalName:'decoder'+i,target:'es2017',minify:true,define:{'import.meta.url':'self.location.href'}}).code;
   const notes=['LICENSE_'+name.toUpperCase(),'LICENSE_PDFJS_'+name.toUpperCase()].map(p=>f.readFileSync(dir+p,'utf8')).join('\n');
   return '/* Embedded '+name+' decoder compiled for offline use.\n'+notes.replace(/\*\//g,'* /')+'\n*/\n'+code;
 });
 return '(function(){'+codes.join('\n')+'\nself.__studioDecoder=function(path){if(path.endsWith("jbig2_nowasm_fallback.js"))return decoder0;if(path.endsWith("openjpeg_nowasm_fallback.js"))return decoder1;throw Error("Unknown asset")};})();\n';
};

const f=require('node:fs'),z=require('node:zlib'),crypto=require('node:crypto'),es=require('esbuild'),postcss=require('postcss'), rewrite=require('regexpu-core')
const read=p=>parts[p] || f.readFileSync(p,'utf8')
const html=read('base.html'), old=html.split('<script>')[1].split('</script>')[0];
if (html.includes('Compatibility support for offline Edge.')) throw Error('Use the original source HTML');
const digest=s=>crypto.createHash('sha256').update(s).digest('base64');
if(!html.includes("script-src 'sha256-"+digest(old)+"'"))throw Error('input hash');
const opts={target:'es2017',charset:'utf8',legalComments:'inline',logLevel:'silent'};
const bundle=(path)=>es.buildSync({...opts,stdin:{contents:read(path),resolveDir:process.cwd(),sourcefile:path},format:'iife',write:false,platform:'browser',bundle:true,minify:true}).outputFiles[0].text;
const shared=bundle('shared.js'),dom=bundle('screen.js');
const licenses=['pako','resize-observer-polyfill','core-js','path2d','web-streams-polyfill','dialog-polyfill'].map(p=>p+' '+JSON.parse(read('node_modules/'+p+'/package.json')).version+'\n'+read('node_modules/'+p+'/LICENSE')).join('\n')+'\n'+read('node_modules/intersection-observer/intersection-observer.js').split('(function()')[0].replace(/\*\//g,'');
const zlibNotice=read('node_modules/text-encoding/LICENSE.md').replace(/\*\//g,'* /')+'\n'+read('node_modules/pako/lib/zlib/inflate.js').split('const adler32')[0];
const intro=`\n/* Compatibility support for offline Edge.\n${zlibNotice}\n${licenses.replace(/\*\//g,'* /')}\n*/\n;(function(){\n'use strict';\nconst nativePdfSupport = typeof structuredClone === 'function' && !!Object.hasOwn && !!Array.prototype.at && !!window.HTMLDialogElement;\nif(!nativePdfSupport){\n${shared}\n}\n${dom}\nconst offlineZ=(function(){const exports={},module={exports};\n${read('node_modules/pako/dist/pako_inflate.es5.min.js')}\nreturn module.exports})();\n`;
const pair=Array.from(old.matchAll(/url\('(H4sI[A-Za-z0-9+/=]+)'\)/g),m=>m[1]);
if(pair.length!==2)throw Error('unexpected PDF.js modules');
let version;
const compat=pair.map((enc,i)=>{
 let code=z.gunzipSync(Buffer.from(enc,'base64')).toString();
 const header=code.slice(0,code.indexOf('*/')+2),v=code.match(/pdfjsVersion = ([0-9.]+)/)[1];
 if(version&&version!==v)throw Error('PDF.js pair mismatch');version=v;
 if(!i){
   // The classic in-process PDF port does not require detaching buffers.
   // Copy them where postMessage transfer cannot be reproduced synchronously.
   const copies=code.match(/structuredClone\((\w+),(\w+)\?\{transfer:\2\}:null\)/g);
   if(!copies||copies.length!==2)throw Error('Unexpected local PDF transport');
   code=code.replace(/structuredClone\((\w+),(\w+)\?\{transfer:\2\}:null\)/g,'structuredClone($1)');
   const a=code.indexOf('PDFWorker._isSameOrigin(window.location,t)||'),b=code.indexOf('new MessageHandler("main","worker",e)',a);
   if(a===-1||b===-1)throw Error('unrecognized worker bootstrap');
   code=code.slice(0,a)+'if(!t.startsWith("blob:"))throw Error("Local worker required");const e=new Worker(t),i='+code.slice(b);
   code=code.replace(/return\(await import\([^)]*this\.workerSrc\)\)\.WorkerMessageHandler/,'return(await globalThis.__studioWorkerFallback()).WorkerMessageHandler');
   if(!code.includes('__studioWorkerFallback'))throw Error('Missing worker fallback')
 }
 code=code.replace(/new RegExp\(("(?:[^"\\]|\\.)*"),"u"\)/g,(full,pat)=>{
   if(!pat.includes('\\\\p{'))return full;
   const re=rewrite(JSON.parse(pat),'u',{unicodePropertyEscapes:'transform',unicodeFlag:'transform'});
   return 'new RegExp('+JSON.stringify(re)+')';
 });
 const compiled=es.transformSync(code,{...opts,format:'iife',minify:true,keepNames:true,define:{'import.meta.url':'self.location.href'}}).code;
 const classic=header+'\n/* Print Studio offline compatibility build. ES2017 and classic worker transport. */\n'+(i?shared+decoders(v):'')+(i?compiled.replaceAll('await import(', 'await self.__studioDecoder('):compiled);

 require('acorn').parse(classic,{ecmaVersion:2017});

 return z.gzipSync(classic,{level:9}).toString('base64')
});
let app=old.slice(old.indexOf(';(function(){\n\'use strict\';'));
if(!app.startsWith(';(function(){'))throw Error('App boundary');
const before=old.slice(0,old.length-app.length);
function swap(start,end,repl){let a=app.indexOf(start),b=app.indexOf(end,a);if(a<0||b<a)throw Error(start);app=app.slice(0,a)+repl+app.slice(b)}
swap('async function inflate(encoded)','async function forPDF(',read('renderer.js').replace('__NATIVE__',JSON.stringify(pair)).replace('__COMPAT__',JSON.stringify(compat)).replace('__VERSION__',JSON.stringify(version)));
swap("   const stream=new Blob([encoded]).stream().pipeThrough(new DecompressionStream('deflate-raw'))","\n }\n async function xml(name)",'   return unpackOffice(encoded,out)');
app=app.replaceAll(':not(section,form)',':not(section):not(form)');
app=app.replace("t.style.aspectRatio=current.g.W+'/'+current.g.H;","$&t.style.setProperty('--thumb-height',100*current.g.H/current.g.W+'%');");
// EdgeHTML uses the original MediaQueryList listener API.
app=app.replace("matchMedia('(max-width:765px)').addEventListener('change',railUpdate);",
 "const railQuery=matchMedia('(max-width:765px)');if(railQuery.addEventListener)railQuery.addEventListener('change',railUpdate);else railQuery.addListener(railUpdate);");
// Use the native offline Save dialog on EdgeHTML when the download attribute is unreliable.
app=app.replace("url=URL.createObjectURL(new Blob([json],{type:'application/json'}))","file=new Blob([json],{type:'application/json'}),url=URL.createObjectURL(file)")
 .replace("'.json';a.click();","'.json';if(navigator.msSaveOrOpenBlob)navigator.msSaveOrOpenBlob(file,a.download);else a.click();")
 .replace("pdfLink=URL.createObjectURL(new Blob([bytes],{type:'application/pdf'}));","const file=new Blob([bytes],{type:'application/pdf'});pdfLink=URL.createObjectURL(file);")
 .replace("$('toast').append(link);link.click();","if(navigator.msSaveOrOpenBlob)link.onclick=e=>{e.preventDefault();navigator.msSaveOrOpenBlob(file,link.download)};$('toast').append(link);link.click();");
app=app.replaceAll('await document.fonts.load(', 'if(document.fonts&&document.fonts.load)await document.fonts.load(')
 .replaceAll('ctx.direction=', 'ctx.direction=ctx.canvas.dir=')
 .replace('if(!splitter.hasPointerCapture(e.pointerId))', "if(!(splitter.hasPointerCapture?splitter.hasPointerCapture(e.pointerId):document.body.classList.contains('resizing')))")
 .replace('useSystemFonts:false,enableXfa:', "useSystemFonts:false,disableFontFace:typeof FontFace!=='function'||!document.fonts,enableXfa:");
const main=es.transformSync(app,{...opts,format:'iife'}).code;
const script=(before+intro+main+'\n})();').replace(/\r\n?/g,'\n');
require('acorn').parse(script,{ecmaVersion:2017});
if(/<\/script/i.test(script))throw Error('unsafe inline HTML');
function legacyCSS(s){
 const root=postcss.parse(s);
 root.walkDecls(d=>{
   const {prop:p,value:v}=d;
   const prev=(prop,value)=>d.cloneBefore({prop,value});
   if(p==='inset-block'){prev('top',v);prev('bottom',v)}
   if(/^(padding|margin)-inline-(start|end)$/.test(p))prev(p.split('-')[0]+(p.endsWith('start')?'-right':'-left'),v);
   if(p==='font-weight'&&/^\d+$/.test(v)&&Number(v)%100)prev(p,String(Math.round(Number(v)/100)*100));
   if(v.includes('#')&&!v.includes('url(')){
     const color=v.replace(/#([a-f\d]{8}|[a-f\d]{4})\b/gi,(_,hex)=>{
       const full=hex.length===4?hex.replace(/./g,x=>x+x):hex;
       const [r,g,b,a]=full.match(/../g).map(n=>parseInt(n,16));
       return 'rgba('+[r,g,b,(a/255).toFixed(4)].join(',')+')'
     });
     if(color!==v)prev(p,color)
   }
   if(p==='inset'){const [a,b=a,c=a,l=b]=v.split(' ');for(const [k,val] of Object.entries({top:a,right:b,bottom:c,left:l}))prev(k,val)}
   if(/^border-inline-(start|end)$/.test(p))prev(p.endsWith('start')?'border-right':'border-left',v);
   if(p==='border-block'){prev('border-top',v);prev('border-bottom',v)}
   if(v.includes('dvh'))prev(p,v.replaceAll('dvh','vh'));
   const fallback=v.replaceAll('dvh','vh');
   let m=fallback.match(/^min\(([^,]+),(.+)\)$/);
   if(m&&/^(width|height|max-width)$/.test(p)){
     if(p==='max-width')prev(p,m[1]);else {
       const fixed=m[1].endsWith('px')?1:2;
       // Extra limits must never change the native cascade.
       d.parent.parent.insertBefore(d.parent,postcss.atRule({name:'supports',params:'not (width: min(1px,2px))',nodes:[postcss.rule({selector:d.parent.selector,nodes:[{prop:p,value:m[fixed]},{prop:'max-'+p,value:m[3-fixed]}]})]}))
     }
   }
   if(fallback.startsWith('clamp('))prev(p,fallback.split(',')[1]);
   if(/^(padding|margin)-(inline|block)$/.test(p)){
     let [box,axis]=p.split('-'),[a,b=a]=v.split(' ');
     prev(box+(axis==='inline'?'-right':'-top'),a);prev(box+(axis==='inline'?'-left':'-bottom'),b)
   }
   if(p==='gap')prev('grid-gap',v);
   if(p==='break-after')prev('page-break-after',v==='page'?'always':v)
 });
 // Expand simple :is() groups in-place and add equivalents for the dynamic
 // panels. Keep these inside the original media queries and in cascade order.
 function expand(sel){
   const m=sel.match(/:is\(([^()]+)\)/);
   if(!m)return [sel];
   return m[1].split(',').flatMap(v=>expand(sel.replace(m[0],v.trim())))
 }
 root.walkRules(rule=>{
   if(!/:is\(|:has\(/.test(rule.selector))return;
   const alt=rule.selectors.flatMap(expand).map(sel=>{
     const m=sel.match(/:has\(#(\w+)(:not\(\[hidden\]\)|\[hidden\])\)/);
     if(!m)return sel;
     const flag='[data-shown-'+m[1].toLowerCase()+']';
     const state=m[2]==='[hidden]'?'[data-old-layout]:not('+flag+')':flag;
     return 'html'+state+' '+sel.replace(m[0],'')
   }).filter(sel=>!sel.includes(':has('));
   if(alt.length)rule.cloneBefore({selector:alt.join(',')})
 });
 return root.toString();
}
const prefix=html.slice(0,html.indexOf('<script>')+8).replace(/(<style(?: media="screen")?>)([\s\S]*?)<\/style>/g,(_,tag,css)=>
 tag+legacyCSS(css)+(tag==='<style>'?'\n'+read('screen.css'):'')+'</style>');
const result=(prefix+script+html.slice(html.indexOf('</script>'))).replace(digest(old),digest(script));
console.log('PDF.js',version,'script',digest(script),'size',Buffer.byteLength(result));
f.writeFileSync('Cards-Duplex-A4.html',result);
