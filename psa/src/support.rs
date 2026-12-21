//! Separate print support session. Windows can validate several tickets
//! before ending the background task. Never open the editor for validation.
use std::sync::{Arc, atomic::{AtomicBool, Ordering}};
use windows::core::Result;
use windows::ApplicationModel::Background::{
    BackgroundTaskCanceledEventHandler, IBackgroundTaskInstance,
};
use windows::Foundation::TypedEventHandler;
use windows::Graphics::Printing::PrintSupport::*;

type Request = PrintSupportPrintTicketValidationRequestedEventArgs;
type Session = PrintSupportExtensionSession;

pub(super) fn run(task: &IBackgroundTaskInstance, trigger: PrintSupportExtensionTriggerDetails) -> Result<()> {
    let session = trigger.Session()?;
    let callback = TypedEventHandler::<Session, Request>::new(|_, args| {
        let request = args.ok()?;
        let deferral = request.GetDeferral()?;
        // The PDC declares independent options only. There are no additional
        // device-specific conflicts to resolve. Do not modify the user's ticket.
        let status = if request.PrintTicket().is_ok() {
            WorkflowPrintTicketValidationStatus::Resolved
        } else {
            WorkflowPrintTicketValidationStatus::Invalid
        };
        let result = request.SetPrintTicketValidationStatus(status);
        let release = deferral.Complete();
        result.and(release)
    });
    let completion = task.GetDeferral()?;
    let closed = Arc::new(AtomicBool::new(false));
    let token = match session.PrintTicketValidationRequested(&callback) {
        Ok(t) => t,
        Err(error) => {
            let _ = completion.Complete();
            return Err(error);
        }
    };
    let finish = {
        let live = session.clone();
        let done = completion.clone();
        let once = closed.clone();
        BackgroundTaskCanceledEventHandler::new(move |_, _| {
            if !once.swap(true, Ordering::SeqCst) {
                let _ = live.RemovePrintTicketValidationRequested(token);
                done.Complete()?;
            }
            Ok(())
        })
    };
    let mut registration = None;
    let started = (|| -> Result<()> {
        registration = Some(task.Canceled(&finish)?);
        session.Start()
    })();
    if started.is_err() && !closed.swap(true, Ordering::SeqCst) {
        if let Some(id) = registration { let _ = task.RemoveCanceled(id); }
        let _ = session.RemovePrintTicketValidationRequested(token);
        let _ = completion.Complete();
    }
    started
}
