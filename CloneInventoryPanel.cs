using System.Diagnostics;
namespace LiveMeter;

sealed class CloneInventoryPanel : Panel
{
    const string ToolUrl="https://github.com/pingwinekZ/zzz_packet_capture_0delay";
    readonly Pill paste=new("Paste ZOD JSON"){Primary=true},browse=new("Choose JSON file");
    readonly Label instructions=new(),status=new(),drop=new(),notice=new();
    readonly LinkLabel tool=new(){Text="Open ZZZ Packet Capture tool",LinkColor=GuiTheme.Accent,ActiveLinkColor=GuiTheme.Text};
    bool busy;
    Font bodyFont;int fontDpi;
    public CloneInventoryPanel()
    {
        BackColor=GuiTheme.Bg;AllowDrop=true;
        foreach(var label in new[]{instructions,status,drop,notice}){label.ForeColor=GuiTheme.Text;label.BackColor=GuiTheme.Bg;Controls.Add(label);}
        instructions.Text="1. Download and extract ZZZ Packet Capture using the link below.\n2. Run zzzgui.exe as administrator. Enable Agents, Discs and W-engines.\n3. Start capture, then launch your live game and log in. Wait for the inventory to appear.\n4. Click Copy ZOD JSON in the capture tool, then Paste ZOD JSON here.\n   You can also choose or drag in an exported .json file.";
        notice.Text="Generates USD_666.bin for the supported 3.4.3 Kaysan server. All 65 server characters remain available; live characters keep their exported progression and equipment. Missing characters receive level 60, M6 and max skills.\n\nClose BOTH the game and server before replacing a save, or the server may overwrite it. Back up your current USD_666.bin first. Save the new file to runtime\\Persistent\\LocalStorage\\USD_666.bin in your server folder when ready.\n\nS-rank discs only. Disc lock/trash flags and unexported account progress are not cloned. Conversion stays on your PC; nothing is uploaded.";
        drop.Text="Drop a ZOD .json file here";drop.TextAlign=ContentAlignment.MiddleCenter;drop.BorderStyle=BorderStyle.FixedSingle;drop.AllowDrop=true;
        Controls.Add(paste);Controls.Add(browse);Controls.Add(tool);GuiTheme.Apply(paste);GuiTheme.Apply(browse);
        paste.Click+=async(_,_)=>{try{if(!Clipboard.ContainsText())throw new InvalidDataException("The clipboard has no JSON text. Click Copy ZOD JSON in the capture tool first.");await Import(Clipboard.GetText());}catch(Exception ex){ShowError(ex);}};
        browse.Click+=async(_,_)=>{using var dialog=new OpenFileDialog{Filter="ZOD JSON (*.json)|*.json",Title="Choose ZOD inventory"};if(dialog.ShowDialog(this)==DialogResult.OK)await ImportFile(dialog.FileName);};
        tool.LinkClicked+=(_,_)=>Process.Start(new ProcessStartInfo(ToolUrl){UseShellExecute=true});
        DragEnter+=OnDragEnterJson;drop.DragEnter+=OnDragEnterJson;DragDrop+=OnDropJson;drop.DragDrop+=OnDropJson;
        status.ForeColor=GuiTheme.Dim;
    }
    void OnDragEnterJson(object sender,DragEventArgs e){if(!busy&&e.Data.GetData(DataFormats.FileDrop) is string[] files&&files.Length==1&&Path.GetExtension(files[0]).Equals(".json",StringComparison.OrdinalIgnoreCase))e.Effect=DragDropEffects.Copy;}
    async void OnDropJson(object sender,DragEventArgs e){if(e.Data.GetData(DataFormats.FileDrop) is string[] files&&files.Length==1)await ImportFile(files[0]);}
    async Task ImportFile(string path){try{if(new FileInfo(path).Length>16*1024*1024)throw new InvalidDataException("JSON file must be smaller than 16 MB.");await Import(await File.ReadAllTextAsync(path));}catch(Exception ex){ShowError(ex);}}
    async Task Import(string json)
    {
        if(busy)return;busy=true;paste.Enabled=browse.Enabled=false;status.Text="Converting inventory…";
        try{
            var result=await Task.Run(()=>ZodImport.Convert(json));
            status.Text=$"Ready: {result.Characters} characters ({result.AddedCharacters} added), {result.Discs:N0} discs, {result.Engines:N0} W-Engines.";
            using var save=new SaveFileDialog{FileName="USD_666.bin",Filter="Server save (*.bin)|*.bin",Title="Save cloned inventory — close game and server before replacing",OverwritePrompt=true};
            if(save.ShowDialog(this)!=DialogResult.OK){status.Text+=" Save cancelled; no file was changed.";return;}
            // Write next to the destination, then replace only after the complete file exists.
            string temp=save.FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{await File.WriteAllBytesAsync(temp,result.Save);File.Move(temp,save.FileName,true);}finally{if(File.Exists(temp))File.Delete(temp);}
            status.Text=$"Saved {Path.GetFileName(save.FileName)} — {result.Characters} characters, {result.Discs:N0} discs, {result.Engines:N0} W-Engines.\nClose the game and server before installing this file.";
        }catch(Exception ex){ShowError(ex);}finally{busy=false;paste.Enabled=browse.Enabled=true;}
    }
    void ShowError(Exception ex){status.Text="Could not convert: "+ex.Message;}
    protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)bodyFont?.Dispose();}
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);float s=DeviceDpi/96f;int P(float v)=>(int)Math.Round(v*s);int w=ClientSize.Width;
        instructions.SetBounds(0,0,w,P(150));tool.SetBounds(0,P(154),w,P(28));
        paste.SetBounds(0,P(198),P(210),P(40));browse.SetBounds(P(224),P(198),P(200),P(40));
        drop.SetBounds(0,P(256),w,P(78));notice.SetBounds(0,P(352),w,P(194));status.SetBounds(0,P(562),w,P(90));
        if(fontDpi!=DeviceDpi){var previous=bodyFont;bodyFont=new Font("Segoe UI",12*DeviceDpi/96f,FontStyle.Regular,GraphicsUnit.Pixel);fontDpi=DeviceDpi;foreach(var label in new Control[]{instructions,notice,status,drop,tool})label.Font=bodyFont;previous?.Dispose();}
    }
}
