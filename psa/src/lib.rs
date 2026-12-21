//! WinRT component activated for one Print Support virtual printer workflow.
//! It has no service, timer, socket, logon hook, or persistent event subscription.
mod support;
use windows::Graphics::Printing::PrintSupport::PrintSupportExtensionTriggerDetails;
use std::ffi::c_void;
use std::sync::{Arc, atomic::{AtomicBool, AtomicI64, Ordering}};
use std::time::{SystemTime, UNIX_EPOCH};
use windows::core::{h,implement,Error,GUID,HRESULT,HSTRING,IInspectable,Interface,Ref,Result};
use windows::ApplicationModel::{Background::*,FullTrustProcessLauncher};
use windows::Foundation::TypedEventHandler;
use windows::Graphics::Printing::Workflow::*;
use windows::Storage::{*,Streams::RandomAccessStream};
use windows::Win32::Foundation::{E_FAIL, E_POINTER, S_FALSE, S_OK, CLASS_E_CLASSNOTAVAILABLE};
use windows::Win32::System::WinRT::{IActivationFactory,IActivationFactory_Impl};

#[implement(IActivationFactory)]
struct Factory;
impl IActivationFactory_Impl for Factory_Impl {
    fn ActivateInstance(&self)->Result<IInspectable>{
        let v:IBackgroundTask=Workflow.into();
        v.cast()
    }
}
#[no_mangle]
pub unsafe extern "system" fn DllGetActivationFactory(name:*const c_void,out:*mut *mut c_void)->HRESULT {
    if out.is_null(){return E_POINTER;}
    *out=std::ptr::null_mut();
    let name=std::mem::ManuallyDrop::new(std::mem::transmute::<*const c_void,HSTRING>(name));
    if &*name!=h!("PrintStudio.Tasks.Workflow") && &*name!=h!("PrintStudio.Tasks.Support"){return CLASS_E_CLASSNOTAVAILABLE;}
    let instance:IActivationFactory=Factory.into();
    *out=instance.into_raw();
    S_OK
}
// The host owns these references for the duration of the activation.
#[no_mangle]
pub extern "system" fn DllCanUnloadNow()->HRESULT { S_FALSE }

type Args=PrintWorkflowVirtualPrinterDataAvailableEventArgs;
type Session=PrintWorkflowVirtualPrinterSession;
fn convert(args:&Args,tmp:&StorageFile)->Result<()>{
    let source=args.SourceContent()?;
    let kind=source.ContentType()?.to_string().to_ascii_lowercase();
    let reader=source.GetInputStream()?;
    let stream=tmp.OpenAsync(FileAccessMode::ReadWrite)?.join()?;
    let result=(|| -> Result<()>{
        let dest=stream.GetOutputStreamAt(0)?;
        match kind.split(';').next().unwrap_or("").trim(){
            "application/pdf"=>{RandomAccessStream::CopyAsync(&reader,&dest)?.join()?;},
            "application/oxps"|"application/vnd.ms-xpsdocument"=>{
                let converter=args.GetPdlConverter(PrintWorkflowPdlConversionType::XpsToPdf)?;
                converter.ConvertPdlAsync(&args.GetJobPrintTicket()?, &reader,&dest)?.join()?;
            },
            _=>return Err(Error::from_hresult(E_FAIL))
        }
        if !dest.FlushAsync()?.join()? {return Err(Error::from_hresult(E_FAIL));}
        Ok(())
    })();
    let closed=stream.Close();
    result?;
    closed?;
    if tmp.GetBasicPropertiesAsync()?.join()?.Size()? < 12 {return Err(Error::from_hresult(E_FAIL));}
    Ok(())
}
fn publish(args:&Args)->Result<()> {
    let root=ApplicationData::Current()?.LocalFolder()?;
    let jobs=root.CreateFolderAsync(h!("Inbox"),CreationCollisionOption::OpenIfExists)?.join()?;
    let now=SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_micros();
    let stem=format!("job-{:020}-{:032x}",now,GUID::new()?.to_u128());
    let tmp=jobs.CreateFileAsync(&HSTRING::from(format!("{stem}.part")),CreationCollisionOption::FailIfExists)?.join()?;
    if let Err(e)=convert(args,&tmp).and_then(|_|tmp.RenameAsync(&HSTRING::from(format!("{stem}.pdf")),NameCollisionOption::FailIfExists)?.join()){
        if let Ok(delete)=tmp.DeleteAsync(StorageDeleteOption::PermanentDelete){let _=delete.join();}
        return Err(e)
    }
    // A complete job is durable even if Windows declines to open a window now.
    // The next manual startup also drains the private Inbox.
    if let Ok(op)=FullTrustProcessLauncher::LaunchFullTrustProcessForCurrentAppWithParametersAsync(h!("receive")){
        let _=op.join();
    }
    Ok(())
}
#[implement(IBackgroundTask)]
struct Workflow;
impl IBackgroundTask_Impl for Workflow_Impl{
    fn Run(&self,instance:Ref<'_,IBackgroundTaskInstance>)->Result<()>{
        let task=instance.ok()?;
        let trigger=task.TriggerDetails()?;
        if let Ok(details)=trigger.cast::<PrintSupportExtensionTriggerDetails>() {
            return support::run(task,details);
        }
        let details=trigger.cast::<PrintWorkflowVirtualPrinterTriggerDetails>()?;
        let session=details.VirtualPrinterSession()?;
        let completion=task.GetDeferral()?;
        let once=Arc::new(AtomicBool::new(false));
        let ticket=Arc::new(AtomicI64::new(0));
        let done=completion.clone();
        let started=once.clone();
        let id=ticket.clone();
        let live=session.clone();
        let handler=TypedEventHandler::<Session,Args>::new(move |_,event|{
            if started.swap(true,Ordering::SeqCst){return Ok(())}
            let result=event.ok().and_then(|data|{
                let status=if publish(data).is_ok(){PrintWorkflowSubmittedStatus::Succeeded}
                    else {PrintWorkflowSubmittedStatus::Failed};
                data.CompleteJob(status)
            });
            let _=live.RemoveVirtualPrinterDataAvailable(id.load(Ordering::SeqCst));
            let _=done.Complete();
            result
        });
        let setup=(|| -> Result<()> {
            ticket.store(session.VirtualPrinterDataAvailable(&handler)?,Ordering::SeqCst);
            session.Start()
        })();
        if setup.is_err()&&!once.swap(true,Ordering::SeqCst){
            let _=session.RemoveVirtualPrinterDataAvailable(ticket.load(Ordering::SeqCst));
            let _=completion.Complete();
        }
        setup
    }
}
