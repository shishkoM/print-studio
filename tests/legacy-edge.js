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
    function click(selector){document.querySelector(selector).click()}
    function count(selector){return document.querySelectorAll(selector).length}
    function checkLayouts(){
        click("[data-format=book]");
        id("showLayout").click();
        wait("book cover",function(){return count(".cellProof[data-page='1'] canvas")===1},function(){
            id("itemNext").click();
            wait("book spread",function(){
                var c=document.querySelectorAll(".cellProof");
                return c.length===2&&c[0].getAttribute("data-page")==="3"&&c[1].getAttribute("data-page")==="2"&&count(".cellProof canvas")===2
            },function(){
                click("[data-format=card]");
                id("showLayout").click();
                wait("paired card",function(){
                    return count(".cellProof[data-side=front][data-page='1'] canvas")&&count(".cellProof[data-side=back][data-page='2'] canvas")
                },function(){
                    click("[data-format=poster]");
                    id("showSource").click();
                    wait("poster map",function(){
                        return count(".mapCell")===4&&count(".overlapBand")===2&&ink(document.querySelector("#lensBoard > canvas"))>5
                    },function(){
                        id("showLayout").click();
                        wait("poster tiles",function(){return count(".tilePiece canvas")===4},function(){
                            var x=document.querySelectorAll(".tilePiece");
                            if(x[0].getBoundingClientRect().left>=x[1].getBoundingClientRect().left||x[0].getBoundingClientRect().top>=x[2].getBoundingClientRect().top)throw Error("incorrect poster geometry");
                            note("PASS preview, import, duplex, 4-page PDF, editor, print raster "+prints[0]+", booklet, card, poster map and tiles, multi-file reorder and 8-page export");done=true;
                        })
                    })
                })
            })
        })
    }
    function checkFiles(bytes,next){
        // Simulate the file picker only. Use the application's real import,
        // order controls, PDF export, and removal inside the offline WebView.
        var picker=id("file"),original=picker.click;
        var extra=new Blob([bytes],{type:"application/pdf"});
        Object.defineProperty(extra,"name",{value:"second.pdf"});
        picker.click=function(){};
        try{id("append").click()}finally{picker.click=original}
        picker.onchange({target:{files:[extra]}});
        wait("two PDFs",function(){return id("total").textContent.trim()==="8"&&front()},function(){
            id("stackToggle").click();
            click("#filelist .fileRow:last-child button:first-of-type");
            if(document.querySelector("#filelist bdi").textContent!=="second.pdf")throw Error("move failed");
            id("orderApply").click();
            wait("ordered preview",front,function(){
                pdf=null;id("export").click();
                wait("combined export",function(){return pdf&&pdf.size>1000&&!id("wait").open},function(){
                    pdf.arrayBuffer().then(function(buf){return PDFLib.PDFDocument.load(buf)}).then(function(doc){
                        if(doc.getPageCount()!==8)throw Error("bad combined PDF");
                        pdf=null;id("stackToggle").click();
                        if(document.querySelector("#filelist bdi").textContent!=="second.pdf")throw Error("order lost");
                        click("#filelist .fileRow:first-child button:last-child");
                        id("orderApply").click();
                        wait("remove PDF",function(){return id("fname").textContent==="sample.pdf"&&front()},next)
                    }).catch(function(e){fail(e.message)})
                })
            })
        })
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
                checkFiles(bytes,function(){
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
                                        setTimeout(checkLayouts,500);
                                    })
                                })
                            }).catch(function(e){fail(e.message)})
                        })
                    })
                })
            })
        })
    });
})();
