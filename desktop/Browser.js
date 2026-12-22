// Injected only into the one-use, loopback desktop page. No listener in the standalone HTML.
(() => {
  'use strict';
  const {token, tag, prefs, version} = JSON.parse(new TextDecoder().decode(
    Uint8Array.from(atob(document.currentScript.dataset.config), c => c.charCodeAt(0))));
  document.currentScript.removeAttribute('data-config');
  history.replaceState(null, '', '/');
  document.title = document.title.replace(/\d+\.\d+\.\d+/,version) + ' · ' + tag;
  const values = new Map(Object.entries(prefs));
  let closed=false, receive, pending=Promise.resolve(), documentOpen=false;
  function stop() {
    if (closed) return;
    closed=true;
    const box=document.createElement('div');
    box.setAttribute('role','alert');
    box.style.cssText='position:fixed;inset:0 0 auto;background:#7c1820;color:white;padding:14px;z-index:2147483647;text-align:center';
    box.textContent='החיבור המקומי לסטודיו נסגר. אפשר עדיין לייצא PDF. להדפסה פתחו את התוכנה מחדש.';
    document.body.appendChild(box);
    if (receive) receive({data:'error|אין חיבור מקומי לתוכנה'});
  }
  async function post(path, body='', extra={}) {
    if (closed) throw Error('closed');
    const res=await fetch('/'+path,{method:'POST',credentials:'omit',cache:'no-store',
      redirect:'error',headers:{'X-Studio':token,...extra},body});
    if(!res.ok)throw Error('local request failed');
    if(path!=='read')await res.arrayBuffer();
    return res;
  }
  function send(path, body, extra) {
    pending=pending.then(()=>post(path,body,extra)).catch(stop);
  }
  const settings=Object.freeze({
    getItem:key=>values.get(key)??null,
    setItem(key,value){values.set(key,String(value));send('pref',JSON.stringify([key,String(value)]))},
    removeItem(key){values.delete(key);send('pref',JSON.stringify([key,null]))}
  });
  Object.defineProperty(window,'studioPreferences',{value:settings});
  const bridge=Object.freeze({
    addEventListener(type,fn) {
      if (type!=='message'||receive) return;
      receive=fn;
      (async()=>{
        while(!closed){
          const messages=await (await post('read')).json();
          for(const data of messages) {
            if(data==='settingsError|'){alert('לא ניתן לשמור את ההגדרה במחשב.');continue}
            if(data.startsWith('job|'))documentOpen=true;
            receive({data});
          }
        }
      })().catch(stop);
    },
    postMessage(message) {
      if(closed)throw Error('החיבור לסטודיו נסגר');
      if(message.startsWith('print|'))documentOpen=true;
      send('call',message);
    },
    postMessageWithAdditionalObjects(message,files) {
      const file=files[0];
      if(files.length!==1||!(file instanceof File)||!file.size||file.size>180*1024*1024)
        throw Error('בחרו מסמך מקומי עד 180 מ״ב.');
      send('office',file,{'X-Request':message,'X-Name':encodeURIComponent(file.name)});
    }
  });
  Object.defineProperty(window,'studioBridge',{value:bridge});
  // Hold a cancellable response open for the lifetime of this one document.
  const life=new AbortController();
  fetch('/lifetime',{method:'POST',body:'',credentials:'omit',cache:'no-store',
    redirect:'error',headers:{'X-Studio':token},signal:life.signal})
    .then(r=>r.arrayBuffer()).then(stop,stop);
  window.addEventListener('pagehide',()=>{
    closed=true;
    life.abort();
    navigator.sendBeacon('/end',token);
  });
  for(const name of ['change','drop'])window.addEventListener(name,e=>{
    if(e.dataTransfer?.files?.length||e.target?.files?.length)documentOpen=true;
  },true);
  window.addEventListener('beforeunload',e=>{
    if(!closed&&documentOpen){
      e.preventDefault();e.returnValue=true;
    }
  });
})();
