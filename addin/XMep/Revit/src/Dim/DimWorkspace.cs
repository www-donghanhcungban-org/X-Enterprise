using System;
using System.Linq;
using Autodesk.Revit.UI;
using F=System.Windows.Forms;
using G=System.Drawing;

namespace XMEP.DimMEP
{
    internal enum DimMode { Quick, Auto, Route }

    internal sealed class DimWorkspace : IDisposable
    {
        private const int NavigationHeight=50;
        private readonly IntPtr owner;
        internal readonly F.Form Form;
        private DimMode mode, requested;
        internal bool ModeChanging { get { return mode!=requested; } }

        internal DimWorkspace(IntPtr owner,DimMode initial)
        {
            this.owner=owner;
            mode=requested=initial;
            Form=AutoUI.Form("X-MEP · Dim",564,372);
            Form.BackColor=G.Color.FromArgb(242,247,250);
        }

        internal static Result Run(ExternalCommandData data,bool automatic)
        { return Run(data,automatic?DimMode.Auto:DimMode.Quick); }

        internal static Result Run(ExternalCommandData data,DimMode initial)
        {
            using(var workspace=new DimWorkspace(data.Application.MainWindowHandle,initial))
            {
                bool placed=false;
                do
                {
                    workspace.mode=workspace.requested;
                    Result result;
                    switch(workspace.mode)
                    {
                        case DimMode.Auto: result=AutoCommand.Run(data,workspace); break;
                        case DimMode.Route: result=RouteCommand.Run(data,workspace); break;
                        default: result=QuickCommand.Run(data,workspace); break;
                    }
                    placed=placed || result==Result.Succeeded;
                }
                while(workspace.ModeChanging);
                return placed?Result.Succeeded:Result.Cancelled;
            }
        }

        internal void Prepare(string step,int width,int height)
        {
            Form.MaximumSize=G.Size.Empty; Form.AutoScrollMinSize=G.Size.Empty;Form.AutoScrollPosition=G.Point.Empty;
            Form.AccessibleName=step;
            Form.ClientSize=new G.Size(width,height+NavigationHeight);
            Form.DialogResult=F.DialogResult.None;
        }

        internal void AddNavigation()
        {
            foreach(F.Control control in Form.Controls) control.Top+=NavigationHeight;
            var bar=new F.Panel{Left=0,Top=0,Width=Form.ClientSize.Width,Height=46,
                BackColor=G.Color.FromArgb(11,31,53),Anchor=F.AnchorStyles.Top|F.AnchorStyles.Left|F.AnchorStyles.Right};
bar.Controls.Add(new F.Label{Text="X-MEP",AutoSize=true,Left=10,Top=11,Font=new G.Font("Segoe UI",11f,G.FontStyle.Bold),ForeColor=G.Color.Turquoise,BackColor=G.Color.Transparent});
bar.Controls.AddRange(new F.Control[]{ModeButton("Dim nhanh",DimMode.Quick,20),ModeButton("Dim tự động",DimMode.Auto,158),ModeButton("Dim tuyến",DimMode.Route,296)});
            Form.Controls.Add(bar);
        }

        private F.Button ModeButton(string text,DimMode target,int left)
        {
            bool selected=mode==target;
            var button=new F.Button{Text=text,Left=left+38,Top=7,Width=127,Font=new G.Font("Segoe UI",8.5f),Height=32,FlatStyle=F.FlatStyle.Flat,
                BackColor=selected?G.Color.FromArgb(0,112,119):G.Color.FromArgb(18,49,71),
                ForeColor=G.Color.White,TabStop=!selected,AccessibleName=text,
                AccessibleDescription=selected?"Chế độ đang dùng":"Chuyển chế độ dim"};
            button.FlatAppearance.BorderSize=0;
            button.Click+=(s,e)=>{
                if(selected) return;
                requested=target;
                Form.DialogResult=F.DialogResult.Cancel;
            };
            return button;
        }

        internal void Message(string title,string text)
        {
            using(var page=new DimPage(this,title,564,250))
            {
                AutoUI.Heading(Form,title,"");
                Form.Controls.Add(new F.TextBox{Left=20,Top=65,Width=524,Height=117,Multiline=true,
                    ReadOnly=true,BackColor=G.Color.White,ScrollBars=F.ScrollBars.Vertical,Text=text});
                var close=new F.Button{Left=420,Top=200,Width=124,Height=30,Text="Đóng",DialogResult=F.DialogResult.OK};
                Form.Controls.Add(close);
                Form.AcceptButton=Form.CancelButton=close;
                page.Show(owner);
            }
        }

        public void Dispose() { var dots=Form.BackgroundImage; Form.BackgroundImage=null; Form.Dispose(); dots?.Dispose(); }
    }

    internal sealed class DimPage : IDisposable
    {
        private readonly DimWorkspace workspace;
        private F.FormClosingEventHandler guard;
        internal F.Form Form { get; private set; }

        internal DimPage(DimWorkspace workspace,string title,int width,int height)
        {
            this.workspace=workspace;
            if(workspace==null) Form=AutoUI.Form(title,width,height);
            else
            {
                Form=workspace.Form;
                workspace.Prepare(title,width,height);
            }
        }

        internal void Guard(F.FormClosingEventHandler validation)
        {
            guard=validation;
            Form.FormClosing+=guard;
        }

        internal F.DialogResult Show(IntPtr owner)
        {
            if(workspace!=null) workspace.AddNavigation();
            // All controls start in 96-DPI units. Scale the newly created page exactly once.
            float factor=Form.DeviceDpi/96f;
            if(factor!=1f){
                var size=Form.ClientSize;
                Form.Scale(new G.SizeF(factor,factor));
                Form.ClientSize=new G.Size((int)Math.Round(size.Width*factor),(int)Math.Round(size.Height*factor));
            }
            return AutoUI.Show(Form,owner);
        }

        public void Dispose()
        {
            if(guard!=null) Form.FormClosing-=guard;
            if(workspace==null) {Form.Dispose(); return;}
            Form.AcceptButton=Form.CancelButton=null;
            var controls=Form.Controls.Cast<F.Control>().ToArray();
            Form.Controls.Clear();
            foreach(var control in controls) control.Dispose();
        }
    }
}
