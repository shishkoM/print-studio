"""Build the desktop app, optional print workflow and single-file GUI installer."""
from pathlib import Path as P
import sys, os, subprocess, hashlib, shutil, xml.etree.ElementTree as ET
import re, gzip, base64, zipfile, io, urllib.request, struct
from desktop.make_icon import icon
root=P(__file__).resolve().parent
os.chdir(root)
out=P("out")
cache=P(".cache")
out.mkdir(exist_ok=True)
cache.mkdir(exist_ok=True)
def run(*args):
    subprocess.run(list(map(str,args)),check=True)
def sha(data):
    return hashlib.sha256(data).hexdigest()
def get(key,name,version,digest,prefixes):
    pkg=cache/(key+'.zip')
    if not pkg.is_file():
        url=f"https://api.nuget.org/v3-flatcontainer/{name}/{version}/{name}.{version}.nupkg"
        with urllib.request.urlopen(url,timeout=120) as r:
            raw=r.read()
        if sha(raw)!=digest: raise ValueError(name+" digest mismatch")
        pkg.write_bytes(raw)
    if sha(pkg.read_bytes())!=digest: raise ValueError(name+" digest mismatch")
    target=cache/key
    with zipfile.ZipFile(pkg) as z:
        for n in z.namelist():
            if n.startswith(prefixes): z.extract(n,target)
    return target
r=get('net48','microsoft.netframework.referenceassemblies.net48','1.0.3','8a7e348538e7eb91351696911689f49e3d4f63f8bab517432bbe159b8b1104a2',('build/',))/'build/.NETFramework/v4.8'
wv=get('webview','microsoft.web.webview2','1.0.3537.50','5ea526bbd728adda0da4d31219267e96460494a427e4894c4e09d9f320f4b9aa',('lib/net462/','runtimes/win-x64/native/','LICENSE.txt','NOTICE.txt'))
co=get('contracts','microsoft.windows.sdk.contracts','10.0.26100.1','933d0aee3bf2ec5ad04d2e19d27609a95eecec4d3ff0f50b222e2e3931819ef9',('ref/netstandard2.0/Windows.Foundation.',))/'ref/netstandard2.0'
sdks=subprocess.check_output(['dotnet','--list-sdks'],text=True).splitlines()
sdk=next(s for s in reversed(sdks) if s.startswith('8.0.'))
csc=P(sdk.split('[',1)[1].rstrip(']'))/sdk.split()[0]/'Roslyn/bincore/csc.dll'
# The release tag, installer, application and printer package must agree. Otzaria
# normalizes away +build suffixes but compares a fourth numeric component.
source_manifest=P('psa/AppxManifest.xml').read_text(encoding='utf-8')
identity=ET.fromstring(source_manifest).find('{*}Identity').attrib
base,default_build=identity['Version'].rsplit('.',1)
build=int(os.environ.get('PRINTSTUDIO_BUILD') or os.environ.get('GITHUB_RUN_NUMBER') or default_build)
if not 1<=build<=65534: raise ValueError('Build must fit a Windows version component')
version=f'{base}.{build}'
stamped=source_manifest.replace('Version="'+identity['Version']+'"','Version="'+version+'"',1)
app_manifest=P('desktop/app.manifest').read_text(encoding='utf-8')
(out/'app.manifest').write_text(re.sub(r'(<assemblyIdentity version=")[0-9.]+',lambda m:m[1]+version,app_manifest,count=1),encoding='utf-8')
version_cs=out/'WindowsVersion.cs'
version_cs.write_text('using System.Reflection;\n'+''.join(
    f'[assembly: Assembly{field}("{version}")]\n'
    for field in ('Version','FileVersion','InformationalVersion'))+
    f'internal static class BuildInfo {{ internal const string Version = "{version}"; }}\n',encoding='utf-8')
(out/'version.txt').write_text(version,encoding='ascii')
print('Windows version',version)
def compile_cs(dest,items,extra=(),options=(),gui=True):
    refs=[r/(s+'.dll') for s in ['mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Xml','System.Runtime.Serialization','System.Web.Extensions','System.IO.Compression','Microsoft.CSharp','Facades/System.Runtime','Facades/System.Runtime.InteropServices.WindowsRuntime']]
    run('dotnet',csc,'-nologo','-target:'+('winexe' if gui else 'exe'),'-platform:x64','-nostdlib+','-optimize+','-codepage:65001','-deterministic','-out:'+str(dest),'-win32manifest:out/app.manifest','-win32icon:desktop/studio.ico',*['-r:'+str(p) for p in refs+list(extra)],*options,version_cs,*items)
html=P('studio/Cards-Duplex-A4.html').read_text(encoding='utf-8')
script=html.split('<script>')[1].split('</script>')[0]
expected=base64.b64encode(hashlib.sha256(script.encode()).digest()).decode()
if "script-src 'sha256-"+expected+"'" not in html:
    raise ValueError("HTML script changed. Update the inline CSP digest after review.")
browser=out/'PrintStudio.html'
# CI supplies the exact file checked by the browser jobs. Local builds always
# regenerate it from this checkout, even when out/ contains an older copy.
expected_browser=os.environ.get('PRINTSTUDIO_BROWSER_SHA256')
if expected_browser:
    if sha(browser.read_bytes())!=expected_browser:
        raise ValueError('Standalone HTML does not match the browser build')
else:
    run('node','studio/build-edge.cjs')
editor=out/'PrintStudio.exe'
dlls=[wv/'lib/net462'/('Microsoft.Web.WebView2.'+s+'.dll') for s in ('Core','WinForms')]
packed=gzip.compress(html.encode('utf-8'),compresslevel=9,mtime=0)
assert gzip.decompress(packed)==P('studio/Cards-Duplex-A4.html').read_bytes()
(out/'studio.html.gz').write_bytes(packed)
resources=['-resource:out/studio.html.gz,studio.html.gz','-resource:desktop/Browser.js,browser.js']
compile_cs(editor,sorted(P('desktop').glob('*.cs')),dlls,resources)
if P('tests/Output.cs').is_file():
    compile_cs(out/'TestOutput.exe',sorted(P('desktop').glob('*.cs'))+[P('tests/Output.cs')],dlls,resources+['-main:PrintStudio.OutputTest'],False)
compile_cs(out/'TestBrowser.exe',sorted(P('desktop').glob('*.cs'))+[P('tests/Browser.cs')],dlls,resources+['-main:PrintStudio.BrowserTest'],False)
# Always build both WinRT tasks from this checkout. The previous prebuilt
# workflow only implemented the print job task.
run('cargo','build','--manifest-path','psa/Cargo.toml','--locked','--release','--target','x86_64-pc-windows-msvc')
workflow=P('psa/target/x86_64-pc-windows-msvc/release/printstudio_workflow.dll')
files={p.name:p.read_bytes() for p in [editor,*dlls,wv/'runtimes/win-x64/native/WebView2Loader.dll',P('psa/Printer.xml'),P('psa/Workflow-Notices.txt')]}
files['PrintWorkflow.dll']=workflow.read_bytes()
for n in ('LICENSE.txt','NOTICE.txt'): files['WebView2-'+n]=(wv/n).read_bytes()
for n,size in [('Icon',44),('Logo',50),('Tile',150)]:files['Assets/'+n+'.png']=icon(size)
# The standalone editor uses exactly the same files as the installed editor.
portable=out/'Portable'
portable.mkdir(exist_ok=True)
portable_files=[]
for name in ('PrintStudio.exe','WebView2Loader.dll','Microsoft.Web.WebView2.Core.dll',
             'Microsoft.Web.WebView2.WinForms.dll','WebView2-LICENSE.txt','WebView2-NOTICE.txt'):
    (portable/name).write_bytes(files[name])
    portable_files.append(portable/name)
files['AppxManifest.xml']=stamped.encode('utf-8')
assert ET.fromstring(files['AppxManifest.xml']).find('{*}Identity').get('Version')==version
mf=ET.fromstring(files['AppxManifest.xml'])
ns={'m':'http://schemas.microsoft.com/appx/manifest/foundation/windows10','p':'http://schemas.microsoft.com/appx/manifest/printsupport/windows10/2'}
app=mf.find('./m:Applications/m:Application',ns)
extension=app.find('./m:Extensions/p:Extension[@Category="windows.printSupportVirtualPrinterWorkflow"]',ns)
for elem,num in [(app,10),(extension,11)]:
    key='{http://schemas.microsoft.com/appx/manifest/uap/windows10/%d}SupportsMultipleInstances'%num
    if elem is None or elem.get(key)!='true':raise ValueError('multi-instance declaration missing')
assert extension.attrib['EntryPoint']==mf.find('.//m:ActivatableClass',ns).attrib['ActivatableClassId']
printer=extension.find('p:PrintSupportVirtualPrinter',ns)
assert printer.get('PdcFile') in files
assert printer.get('DisplayName')=='ms-resource:PrinterName'
ns['s']='http://schemas.microsoft.com/appx/manifest/printsupport/windows10'
support=app.find('./m:Extensions/s:Extension[@Category="windows.printSupportExtension"]',ns)
assert support.get('EntryPoint') in {c.get('ActivatableClassId') for c in mf.findall('.//m:ActivatableClass',ns)}
def compile_printer_resources(identity):
    # The print deployment extension resolves its display name through MRT,
    # even though a literal also passes generic AppxManifest validation.
    sdk=P(os.environ['ProgramFiles(x86)'])/'Windows Kits'/'10'/'bin'
    candidates=[p for p in sdk.glob('10.0.*/x64/makepri.exe')
                if int(p.parents[1].name.split('.')[2])>=26100]
    if not candidates:
        raise RuntimeError('Install Windows SDK 10.0.26100 or newer with MakePri.exe.')
    tool=max(candidates,key=lambda p:tuple(map(int,p.parents[1].name.split('.'))))
    import tempfile
    with tempfile.TemporaryDirectory(dir=cache.resolve()) as temp:
        work=P(temp)
        folder=work/'project'
        for lang in ('he-IL','en-US'):
            strings=folder/'Strings'/lang
            strings.mkdir(parents=True)
            shutil.copyfile('psa/Resources.resw',strings/'Resources.resw')
        config=work/'config.xml'
        result=work/'resources.pri'
        dump=work/'dump.xml'
        run(tool,'createconfig','/cf',config,'/dq','en-US','/pv','10.0','/o')
        # Bundle both languages in the MSIX. Do not create satellite packages.
        doc=ET.parse(config)
        for child in list(doc.getroot()):
            if child.tag.split('}')[-1].lower()=='packaging':
                doc.getroot().remove(child)
        doc.write(config,encoding='utf-8',xml_declaration=True)
        run(tool,'new','/pr',folder,'/cf',config,'/in',identity,'/of',result,'/o')
        run(tool,'dump','/if',result,'/of',dump,'/dt','detailed','/o')
        index=ET.tostring(ET.parse(dump).getroot(),encoding='unicode')
        if 'PrinterName' not in index or 'Print Studio 5' not in index:
            raise ValueError('Missing printer display name in resources.pri')
        print('PASS printer name resource',identity,result.stat().st_size)
        return result.read_bytes()

files['resources.pri']=compile_printer_resources(mf.find('m:Identity',ns).get('Name'))
types=ET.Element('Types',xmlns='http://schemas.openxmlformats.org/package/2006/content-types')
for ext,mime in {'pri':'application/octet-stream','png':'image/png','txt':'text/plain','dll':'application/octet-stream','exe':'application/octet-stream','xml':'application/xml'}.items():
    ET.SubElement(types,'Default',Extension=ext,ContentType=mime)
for n,mime in [('AppxBlockMap','blockmap'),('AppxManifest','manifest')]:
    ET.SubElement(types,'Override',PartName='/'+n+'.xml',ContentType='application/vnd.ms-appx.'+mime+'+xml')
bm=ET.Element('BlockMap',xmlns='http://schemas.microsoft.com/appx/2010/blockmap',HashMethod='http://www.w3.org/2001/04/xmlenc#sha256')
def blocks(data):
    for offset in range(0,len(data),65536):
        yield base64.b64encode(hashlib.sha256(data[offset:offset+65536]).digest()).decode()
msix=out/'PrintStudio5.msix'
with zipfile.ZipFile(msix,'w',compression=zipfile.ZIP_STORED,allowZip64=False) as z:
    for n,data in files.items():
        node=ET.SubElement(bm,'File',Name=n.replace('/',chr(92)),Size=str(len(data)),LfhSize=str(30+len(n.encode())))
        for h in blocks(data):ET.SubElement(node,'Block',Hash=h)
        z.writestr(zipfile.ZipInfo(n),data)
    for n,doc in [('AppxBlockMap.xml',bm),('[Content_Types].xml',types)]:
        z.writestr(zipfile.ZipInfo(n),ET.tostring(doc,encoding='utf-8',xml_declaration=True))
data=msix.read_bytes()
with zipfile.ZipFile(msix) as z:
    assert z.testzip() is None
    for f in ET.fromstring(z.read('AppxBlockMap.xml')):
        n=f.get('Name').replace(chr(92),'/')
        entry=z.getinfo(n)
        assert entry.compress_type==0 and int(f.get('Size'))==entry.file_size
        assert int(f.get('LfhSize'))==30+sum(struct.unpack_from('<HH',data,entry.header_offset+26))
        assert list(blocks(z.read(n)))==[b.get('Hash') for b in f]
    for n in z.namelist():
        if n.endswith('.xml'): ET.fromstring(z.read(n))
meta=out/'Package.cs'
meta.write_text('namespace PrintStudio.Setup { static class Package { public const string Sha="'+sha(data).upper()+'"; } }')
setup=out/'PrintStudio-Setup.exe'
refs=[co/('Windows.Foundation.'+n+'Contract.winmd') for n in ('Foundation','UniversalApi')]
items=[*sorted(P('setup').glob('*.cs')),meta]
embed=['-resource:out/PrintStudio5.msix,PrintStudio5.msix']
compile_cs(setup,items,refs,embed)
if P('tests/Windows.cs').is_file():compile_cs(out/'TestWindows.exe',items+['tests/Windows.cs'],refs,embed+['-main:TestWindows'],False)
for exe in [editor,setup]:
    b=exe.read_bytes()
    off=struct.unpack_from('<I',b,60)[0]
    assert struct.unpack_from('<H',b,off+24+68)[0]==2
    for forbid in ['powershell.exe','cmd.exe','pwsh.exe']:
        assert forbid.encode('utf-16le') not in b.lower()
    print('Windows GUI',exe,sha(b))
assert data in setup.read_bytes()
assert packed in editor.read_bytes()
print('Setup bytes',setup.stat().st_size,'Editor gzip bytes',len(packed))
if base=='5.7.0' and setup.stat().st_size>5464064: raise ValueError('Installer grew beyond the original 5.7.0 build')
(out/'SHA256SUMS.txt').write_text(''.join(sha(p.read_bytes())+'  '+p.relative_to(out).as_posix()+'\n' for p in (setup,msix,browser,*portable_files)))
