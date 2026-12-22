using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.ComponentModel;

namespace PrintStudio.Setup {
    internal sealed class Wizard:Form {
        readonly Color ink=Color.FromArgb(21,49,66),accent=Color.FromArgb(0,103,97);
        readonly RadioButton pdf,auto,editor;
        readonly CheckBox desktop;
        readonly Button install,launch,help;
        readonly Label status;
        readonly ProgressBar progress;
        bool busy,installed,verifyOnly;
        readonly Panel body;
        internal Wizard(){
            Text="התקנת סטודיו להדפסה";
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            Font=new Font("Segoe UI",10);
            RightToLeft=RightToLeft.Yes;
            ForeColor=ink;BackColor=Color.White;
            ClientSize=new Size(624,612);MinimumSize=new Size(495,430);
            AutoScroll=true;MaximizeBox=false;
            body=new Panel{Size=new Size(624,612),Location=new Point(0,0),BackColor=Color.White};
            Controls.Add(body);
            var top=new Panel{BackColor=ink,Bounds=new Rectangle(0,0,624,92)};
            body.Controls.Add(top);
            top.Controls.Add(new PictureBox{Bounds=new Rectangle(535,17,60,60),Image=Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom});
            top.Controls.Add(new Label{Text="סטודיו להדפסה",Bounds=new Rectangle(150,8,365,47),Font=new Font("Segoe UI",21,FontStyle.Bold),ForeColor=Color.White});
            top.Controls.Add(new Label{Text="Print Studio  /  "+BuildInfo.Version+"  /  Windows x64",RightToLeft=RightToLeft.No,TextAlign=ContentAlignment.MiddleRight,Bounds=new Rectangle(90,54,422,24),ForeColor=Color.FromArgb(164,231,218)});
            AddLabel("איך תרצו להעביר מסמכים לסטודיו?",104,33,13,true);
            pdf=Choice("עורך ומדפסת PDF מקומית",145,"שמירה בשם קובץ לבחירתכם. העורך יקרא קבצים מתיקיית Print Studio PDF. הוספת המדפסת דורשת אישור מנהל.");
            editor=Choice("עורך בלבד",231,"התקנה למשתמש הנוכחי ללא הרשאות מנהל. אפשר לפתוח מסמכים קיימים או להוסיף את מדפסת ה־PDF ידנית.");
            auto=Choice("מדפסת אוטומטית  ·  גרסת ניסיון",317,"פתיחה ישירה בהדפסה מתוכנות אחרות. נדרשים Windows 11 בגרסת 24H2 ומעלה ואישור מנהל לחבילת MSIX לא חתומה.");
            auto.Enabled=Program.CanRegister;
            pdf.Checked=true;
            desktop=new CheckBox{Bounds=new Rectangle(28,402,568,30),Text="יצירת קיצורי דרך לעורך ולתיקיית הקליטה על שולחן העבודה",Checked=true};
            body.Controls.Add(desktop);
            status=AddLabel("",440,62,10,false);
            status.BackColor=Color.FromArgb(235,246,245);status.Padding=new Padding(9,6,9,4);status.ForeColor=accent;
            progress=new ProgressBar{Bounds=new Rectangle(28,505,568,5),Visible=false,Style=ProgressBarStyle.Marquee};
            body.Controls.Add(progress);
            install=ActionButton("התקנה",407,189,true);
            launch=ActionButton("פתיחת העורך",220,173,false);launch.Enabled=false;
            help=ActionButton("הוספה ידנית",28,178,false);
            install.Click+=Install;
            help.Click+=(s,e)=>{
                if(!auto.Checked){Manual();return;}
                try{Process.Start(new ProcessStartInfo("ms-settings:printers"){UseShellExecute=true});}
                catch(Exception ex){Program.Error(ex);}
            };
            launch.Click+=(s,e)=>{try{Process.Start(new ProcessStartInfo(Payload.Editor){UseShellExecute=true,WorkingDirectory=Payload.Folder});}catch(Exception ex){Program.Error(ex);}};
            foreach(var r in new[]{pdf,editor,auto})r.CheckedChanged+=(s,e)=>RefreshChoice();
            AddLabel("אפשר לסגור את המתקין בסיום. הקבצים המקוריים נשארים אצלכם.",573,30,9,false);
            AcceptButton=install;
            FormClosing+=(s,e)=>{if(busy&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            Shown+=(s,e)=>{
                var area=Screen.FromControl(this).WorkingArea;
                if(Height>area.Height||Width>area.Width){Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));CenterToScreen();}
            };
            RefreshChoice();
        }
        Label AddLabel(string text,int top,int height,float size,bool bold){
            var label=new Label{Bounds=new Rectangle(28,top,568,height),Text=text,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
            body.Controls.Add(label);return label;
        }
        RadioButton Choice(string title,int top,string text){
            var r=new RadioButton{Bounds=new Rectangle(28,top,568,29),Text=title,Font=new Font("Segoe UI",11,FontStyle.Bold),ForeColor=accent};
            body.Controls.Add(r);
            var label=AddLabel(text,top+30,53,10,false);
            label.Width-=22;label.Click+=(s,e)=>{if(r.Enabled)r.Checked=true;};label.Cursor=Cursors.Hand;
            return r;
        }
        Button ActionButton(string text,int left,int width,bool primary){
            var b=new Button{Text=text,BackColor=primary?accent:Color.White,ForeColor=primary?Color.White:ink,Bounds=new Rectangle(left,521,width,43),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,FontStyle.Bold)};
            b.FlatAppearance.BorderColor=primary?accent:Color.FromArgb(175,198,198);body.Controls.Add(b);return b;
        }
        void RefreshChoice(){
            verifyOnly=false;
            help.Text=auto.Checked?"מדפסות וסורקים":"הוספה ידנית";
            desktop.Enabled=!auto.Checked;
            install.Text=auto.Checked?"התקנה אוטומטית":pdf.Checked?"התקנה והוספה":"התקנת העורך";
            status.Text=auto.Checked?"לאחר רישום החבילה נבדוק ש־Windows יצר את המדפסת Print Studio 5 עבור המשתמש הנוכחי.":pdf.Checked?"שם המדפסת יהיה Print Studio 5 (PDF). המתקין לא משנה את מדפסת ברירת המחדל.":"העורך יופיע בתפריט התחל בשם Print Studio 5 (PDF).";
        }
        internal void Manual(){
            var result=MessageBox.Show(this,
            "בחרו ״עורך בלבד״ והתקינו. בהגדרות Windows פתחו ״מדפסות וסורקים״. בחרו ״הוסף התקן״, ״הוסף ידנית״ ואז מדפסת מקומית עם הגדרות ידניות.\n\n"+
            "1. השתמשו ביציאה קיימת בשם ‎PORTPROMPT:‎.\n2. בחרו יצרן Microsoft ומנהל התקן Microsoft Print To PDF.\n3. הקלידו את השם ‎Print Studio 5 (PDF)‎. אין צורך לשתף את המדפסת.\n\n"+
            "פתחו את העורך. בהדפסה שמרו קובץ בשם חדש בתיקיית Print Studio PDF שבקיצור הדרך. אפשר להשתמש גם במדפסת ה־PDF המובנית ללא הוספת תור.\n\nלפתוח את הגדרות המדפסות?",
            "הוספת מדפסת ידנית",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button1,MessageBoxOptions.RightAlign|MessageBoxOptions.RtlReading);
            if(result==DialogResult.Yes)try{Process.Start(new ProcessStartInfo("ms-settings:printers"){UseShellExecute=true});}catch(Exception ex){Program.Error(ex);}
        }
        async Task<bool> ConfirmQueue(bool direct,int seconds){
            var clock=Stopwatch.StartNew();
            do {
                int left=Math.Max(0,seconds-(int)clock.Elapsed.TotalSeconds);
                status.Text=direct?"ממתין להופעת המדפסת Print Studio 5 ברשימת המדפסות… עד "+left+" שניות.":"בודק את מדפסת ה־PDF…";
                if(await Task.Run(()=>direct?Printer.Present("Print Studio 5"):Printer.Matches()))return true;
                if(left==0)break;
                await Task.Delay(600);
            }while(true);
            return false;
        }
        async Task ShowQueueResult(bool direct,int seconds){
            bool ready=await ConfirmQueue(direct,seconds);
            if(direct){
                verifyOnly=true;
                install.Text="בדיקה חוזרת";
                status.Text=ready?"המדפסת Print Studio 5 זמינה. פתחו מחדש את Word ובחרו בה להדפסת ניסיון.":
                    "החבילה נרשמה, אך Print Studio 5 לא הופיעה. נסו בדיקה חוזרת או בחרו למעלה בעורך ומדפסת PDF מקומית.";
            }else{
                status.Text=ready?"ההתקנה הושלמה. פתחו את העורך ושמרו PDF בשם חדש בתיקיית Print Studio PDF.":
                    "מדפסת ה־PDF לא אומתה. ניתן לפתוח את העורך ולגרור אליו קובץ, או לבחור בהוספה ידנית.";
            }
        }
        async void Install(object sender,EventArgs e){
            if(busy)return;
            busy=true;
            bool direct=auto.Checked,add=pdf.Checked;
            foreach(var c in new Control[]{install,launch,help,pdf,editor,auto,desktop})c.Enabled=false;
            progress.Visible=true;
            try{
                if(direct&&verifyOnly){await ShowQueueResult(true,8);return;}
                if(!direct){
                    status.Text="מחלץ את העורך ובודק את הקבצים…";
                    await Task.Run(()=>Payload.Extract(Payload.Folder));
                    installed=true;
                    Payload.InstallUser(desktop.Checked);
                    if(!add){status.Text="העורך מותקן. פתחו אותו מכאן או מתפריט התחל. ניתן גם להוסיף מדפסת ידנית.";return;}
                    if(await Task.Run(()=>Printer.Matches())){status.Text="העורך והמדפסת מוכנים. שמרו קובצי PDF בתיקיית Print Studio PDF.";return;}
                }
                status.Text="ממתין לאישור Windows ולרישום המדפסת…";
                int code=await Task.Run(()=>Program.Elevate(direct?"--register-auto":"--add-pdf"));
                if(code!=0){
                    status.Text=direct?"הרישום לא הושלם. בחרו במסלול ה־PDF להתקנה נפרדת.":"העורך מותקן. הוספת המדפסת לא הושלמה. אפשר להשתמש ב־Microsoft Print to PDF.";
                    return;
                }
                await ShowQueueResult(direct,direct?25:5);
            } catch(Win32Exception ex) when(ex.NativeErrorCode==1223){
                status.Text=direct?"הרישום בוטל.":"העורך מותקן. האישור להוספת מדפסת בוטל.";
            } catch(Exception ex){
                Program.Error(ex);status.Text="הפעולה לא הושלמה. אפשר לנסות שוב או לבחור במסלול אחר.";
            } finally {
                progress.Visible=false;busy=false;install.Enabled=help.Enabled=editor.Enabled=pdf.Enabled=true;
                launch.Enabled=installed;auto.Enabled=Program.CanRegister;desktop.Enabled=!auto.Checked;
            }
        }
    }
}
