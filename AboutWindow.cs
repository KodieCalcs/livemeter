using System.Diagnostics;
using System.Reflection;

namespace LiveMeter;

sealed class AboutWindow : Form
{
    const string SourceUrl="https://gitlab.com/na-group9403544/livelog";
    internal AboutWindow()
    {
        Text="About LiveMeter — licenses";
        AccessibleName="About LiveMeter and licenses";
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(780,580);MinimumSize=new Size(540,400);
        StartPosition=FormStartPosition.CenterParent;
        BackColor=GuiTheme.Bg;ForeColor=GuiTheme.Text;
        Font=new Font("Segoe UI",10);
        MinimizeBox=false;ShowInTaskbar=false;

        var heading=new Label{Dock=DockStyle.Top,Height=44,Padding=new Padding(16,12,0,0),Text="LiveMeter "+Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)};
        var source=new LinkLabel{Dock=DockStyle.Top,Height=38,Padding=new Padding(16,4,0,0),Text="Source code: "+SourceUrl,LinkColor=GuiTheme.Accent,ActiveLinkColor=GuiTheme.Accent,VisitedLinkColor=GuiTheme.Accent,AccessibleName="Open LiveMeter source code on GitLab"};
        source.LinkClicked+=(_,_)=>{
            try{Process.Start(new ProcessStartInfo(SourceUrl){UseShellExecute=true});}
            catch(Exception ex){MessageBox.Show(this,"Could not open the source page.\n\n"+SourceUrl+"\n\n"+ex.Message,"LiveMeter source",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        };
        var notices=new TabControl{Dock=DockStyle.Fill,AccessibleName="License notices"};
        AddNotice(notices,"LiveMeter (AGPL)","license.app");
        AddNotice(notices,"FreeType","license.freetype");
        AddNotice(notices,"Pillow","license.pillow");
        AddNotice(notices,"GUI rasterizer","license.raster");
        var bottom=new Panel{Dock=DockStyle.Bottom,Height=52,Padding=new Padding(10)};
        var close=new Button{Text="Close",Dock=DockStyle.Right,Width=100,DialogResult=DialogResult.OK,AccessibleName="Close About LiveMeter"};
        bottom.Controls.Add(close);AcceptButton=CancelButton=close;
        Controls.Add(notices);Controls.Add(bottom);Controls.Add(source);Controls.Add(heading);
    }
    static void AddNotice(TabControl tabs,string title,string resource)
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        using var reader=stream==null?null:new StreamReader(stream);
        var text=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,MaxLength=0,BackColor=GuiTheme.Surface,ForeColor=GuiTheme.Text,Font=new Font("Consolas",10),AccessibleName=title+" license text",Text=reader?.ReadToEnd()??"This license notice is unavailable in this build. See the source code repository."};
        text.Select(0,0);
        var page=new TabPage(title){Padding=new Padding(8)};page.Controls.Add(text);tabs.TabPages.Add(page);
    }
}
