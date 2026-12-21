(function () {
    "use strict";
    var done=false, stage="initializing", pdf, prints=[], error="";
    function note(s){if(!done)document.title=s}
    function fail(reason){
        note("FAIL "+stage+" - "+reason);
        done=true;
    }
    function id(k){return document.getElementById(k)}
    function ink(canvas){
        if(!canvas||!canvas.width||!canvas.height)return 0;
        var data=canvas.getContext("2d").getImageData(0,0,canvas.width,canvas.height).data;
        var n=0;
        for(var i=0;i<data.length;i+=32)if(data[i+3]&&Math.min(data[i],data[i+1],data[i+2])<225)n++;
        return n;
    }
    window.addEventListener("error",function(e){
        fail((e.message||"resource error")+" L"+e.lineno+" C"+e.colno+" "+(e.error&&e.error.stack||"").slice(0,160))
    });
    window.addEventListener("unhandledrejection",function(e){fail("promise "+String(e.reason))});
    if(window.console&&console.warn){
        var warn=console.warn;
        console.warn=function(){error=Array.prototype.join.call(arguments," ").slice(0,185);warn.apply(console,arguments)};
    }
    function wait(label,check,after){
        stage=label;note("Testing "+label);
        var start=Date.now();
        var t=setInterval(function(){
            if(done){clearInterval(t);return}
            try{
                if(check()){clearInterval(t);after();return}
                if(Date.now()-start>18000){
                    clearInterval(t);
                    fail("timeout "+error+" "+(id("shade")||{}).textContent+" "+(id("toast")||{}).textContent);
                }
            }catch(e){clearInterval(t);fail(e.message+" "+(e.stack||"").slice(0,135))}
        },250)
    }
    function front(){return id("shade").hidden&&ink(document.querySelector("#frontCanvas canvas"))>80}
    window.addEventListener("load",function(){
        wait("embedded preview",front,function(){
            var orig=URL.createObjectURL;
            URL.createObjectURL=function(blob){if(blob.type==="application/pdf")pdf=blob;return orig.call(URL,blob)};
            window.print=function(){
                var imgs=document.querySelectorAll("#printArea img");
                for(var j=0;j<imgs.length;j++){
                    var c=document.createElement("canvas");
                    c.width=150;c.height=200;c.getContext("2d").drawImage(imgs[j],0,0,150,200);
                    prints.push(ink(c));
                }
            };
            var save=function(blob){pdf=blob;return true};
            if(navigator.msSaveOrOpenBlob)Object.defineProperty(navigator,"msSaveOrOpenBlob",{value:save,configurable:true});
            document.addEventListener("click",function(e){if(e.target.tagName==="A"&&e.target.download)e.preventDefault()},true);
            var binary=atob("__SAMPLE__"), bytes=new Uint8Array(binary.length);
            for(var i=0;i<binary.length;i++)bytes[i]=binary.charCodeAt(i);
            var file=new Blob([bytes],{type:"application/pdf"});
            Object.defineProperty(file,"name",{value:"sample.pdf"});
            id("file").onchange({target:{files:[file]}});
            wait("local PDF",function(){return id("fname").textContent==="sample.pdf"&&id("total").textContent.trim()==="4"&&front()},function(){
                document.querySelector("[data-mode=regular]").click();
                wait("duplex",function(){return id("total").textContent.trim()==="2"&&front()&&ink(document.querySelector("#backCanvas canvas"))>50},function(){
                    id("export").click();
                    wait("export",function(){return pdf&&pdf.size>1000&&!id("wait").open},function(){
                        pdf.arrayBuffer().then(function(buf){return PDFLib.PDFDocument.load(buf)}).then(function(doc){
                            if(doc.getPageCount()!==4)throw Error("bad page count");
                            id("editPages").click();
                            wait("editor",function(){return id("organizer").open&&document.querySelectorAll("#pageTiles button").length>=4},function(){
                                id("cancelPages").click();
                                document.querySelector("[data-mode=single]").click();
                                id("dpi").value="150";
                                id("trial").click();
                                wait("print",function(){return prints.length>0},function(){
                                    if(prints[0]<5)throw Error("blank print");
                                    note("PASS preview, import, duplex, 4-page PDF, editor, print raster "+prints[0]);done=true;
                                })
                            })
                        }).catch(function(e){fail(e.message)})
                    })
                })
            })
        })
    });
})();
