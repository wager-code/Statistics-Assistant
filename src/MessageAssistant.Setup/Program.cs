using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MessageAssistant.Setup;
internal static class Program
{
    [STAThread] static void Main(string[] args)
    {
        if(args.Length==2&&args[0]=="--verify-embedded-payload"){VerifyEmbeddedPayload(args[1]);return;}
        ApplicationConfiguration.Initialize();
        bool uninstall=args.Contains("--uninstall")||Assembly.GetExecutingAssembly().GetManifestResourceInfo("payload.zip") is null;
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",SetupEngine.Product);
        if(uninstall)
        {
            // Run the uninstaller from an owned temporary copy, so installed files can be removed.
            string? exe=Environment.ProcessPath;
            if(exe!=null&&Path.GetFullPath(exe).StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            {
                string temporary=Path.Combine(Path.GetTempPath(),"WeChatMessageAssistant-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");File.Copy(exe,temporary);
                Process.Start(new ProcessStartInfo(temporary){UseShellExecute=true,ArgumentList={"--uninstall"}});return;
            }
        }
        var form=new SetupForm(root,uninstall);
        int capture=Array.IndexOf(args,"--capture-dir");
        if(capture>=0&&capture+1<args.Length)
        {
            string directory=Path.GetFullPath(args[capture+1]);if(Directory.Exists(directory))throw new InvalidOperationException("Capture directory must be new.");Directory.CreateDirectory(directory);
            form.Shown+=async(_,_)=>{await Task.Delay(100);using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height));bitmap.Save(Path.Combine(directory,"setup.png"));form.Close();};
        }
        Application.Run(form);
    }
    private static void VerifyEmbeddedPayload(string destination)
    {
        string root=Path.GetFullPath(destination);bool created=false;
        try{
            if(File.Exists(root)||Directory.Exists(root))throw new InvalidOperationException("Self-test destination must be new.");
            Directory.CreateDirectory(root);created=true;File.WriteAllText(Path.Combine(root,".embedded-self-test-owner"),"MessageAssistant embedded payload self-test");
            using var payload=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")??throw new InvalidDataException("No embedded payload.");
            string payloadHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));payload.Position=0;
            var record=SetupEngine.Install(payload,root);
            foreach(var item in record.Files)if(SetupEngine.Hash(SetupEngine.Contained(root,record.Directory+"/"+item.Key))!=item.Value)throw new InvalidDataException("Embedded payload hash mismatch.");
            SetupEngine.Uninstall(root);if(Directory.Exists(Path.Combine(root,"versions")))throw new InvalidDataException("Self-test uninstall was incomplete.");
            File.WriteAllText(Path.Combine(root,"embedded-verification.json"),System.Text.Json.JsonSerializer.Serialize(new{Success=true,Files=record.Files.Count,record.Version,PayloadSha256=payloadHash,EmbeddedPayloadVerified=true,ExtractedFilesRemoved=true,UserProfileRegistryOrShortcutsModified=false,RealApplicationStarted=false}));
        }catch(Exception ex){Environment.ExitCode=1;if(created)File.WriteAllText(Path.Combine(root,"embedded-verification.json"),System.Text.Json.JsonSerializer.Serialize(new{Success=false,ErrorCode="0x"+ex.HResult.ToString("X8"),UserProfileRegistryOrShortcutsModified=false,RealApplicationStarted=false}));}
    }
}
internal sealed class SetupForm:Form
{
    private static string VersionLabel { get { var version=Assembly.GetExecutingAssembly().GetName().Version!;return $"V{version.Major}.{version.Minor}"; } }
    private readonly string root;private readonly bool uninstall;
    private bool complete;
    private bool working;
    private readonly Button action=new(){AutoSize=true,Text="安装"};
    private readonly ProgressBar progress=new(){Dock=DockStyle.Top,Height=18};
    private readonly Label status=new(){AutoSize=true,MaximumSize=new(520,0)};
    public SetupForm(string root,bool uninstall)
    {
        this.root=root;this.uninstall=uninstall;Text=uninstall?"卸载消息助手":"安装消息助手 "+VersionLabel;ClientSize=new(580,350);StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;Font=new("Microsoft YaHei UI",10);BackColor=Color.FromArgb(246,248,246);ForeColor=Color.FromArgb(37,59,49);
        action.BackColor=Color.FromArgb(23,132,98);action.ForeColor=Color.White;action.FlatStyle=FlatStyle.Flat;action.FlatAppearance.BorderSize=0;action.Padding=new(14,10,14,10);action.MinimumSize=new(180,44);action.Margin=new(0,12,0,0);
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new(26),FlowDirection=FlowDirection.TopDown,WrapContents=false};Controls.Add(panel);
        panel.Controls.Add(new Label{Text=uninstall?"卸载应用，保留消息数据":"消息助手 · "+VersionLabel+" 待验收版",AutoSize=true,Font=new(Font.FontFamily,17,FontStyle.Bold),Margin=new(0,0,0,18)});
        panel.Controls.Add(new Label{Text=uninstall?"卸载前请关闭所有消息助手窗口。消息、规则和备份保留在当前用户的数据目录。":"仅安装到当前Windows用户，无需管理员权限。只接收你开启监控的群；群名自动补全、完整群目录和长时间完整性尚未验收。",AutoSize=true,MaximumSize=new(520,0),Margin=new(0,0,0,14)});
        panel.Controls.Add(new Label{Text=root,AutoSize=true,MaximumSize=new(520,0),Margin=new(0,0,0,12)});
        panel.Controls.Add(progress);progress.Width=510;panel.Controls.Add(status);panel.Controls.Add(action);action.Text=uninstall?"确认卸载":"安装到当前用户";action.Click+=async(_,_)=>{if(complete)Close();else await Execute();};FormClosing+=(_,e)=>{if(working)e.Cancel=true;};
    }
    private async Task Execute()
    {
        working=true;action.Enabled=false;
        try
        {
            if(uninstall)
            {
                await Task.Run(()=>SetupEngine.Uninstall(root));RemoveRegistration();status.Text="应用已卸载，消息数据和备份已保留。临时卸载程序可在关闭后删除。";progress.Value=100;
            }
            else
            {
                status.Text="正在校验并安装文件…";
                using var payload=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")??throw new InvalidDataException("安装资源缺失。");
                var record=await Task.Run(()=>SetupEngine.Install(payload,root,value=>BeginInvoke(new Action(()=>progress.Value=value))));
                Register(record);status.Text="安装完成。请从开始菜单打开“消息助手”。旧便携版的数据不会自动导入，可在本地数据页面恢复其备份。";
            }
            complete=true;action.Text="关闭";action.Enabled=true;
        }
        catch(Exception ex){status.Text=ex is IOException?"文件仍被占用或目录不可写。请正常退出助手及微信后重试。":ex.Message;action.Enabled=true;}
        finally{working=false;}
    }
    private const string RegistryPath=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WeChatMessageAssistant";
    private static string Shortcut=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),"Programs","消息助手.lnk");
    private void Register(InstallationRecord record)
    {
        string directory=SetupEngine.Contained(root,record.Directory),exe=Path.Combine(directory,"MessageAssistant.exe"),remove=Path.Combine(directory,"MessageAssistant.Uninstall.exe");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try{dynamic link=shell.CreateShortcut(Shortcut);try{link.TargetPath=exe;link.WorkingDirectory=directory;link.Description="消息助手 "+VersionLabel;link.Save();}finally{Marshal.FinalReleaseComObject(link);}}finally{Marshal.FinalReleaseComObject(shell);}
        using var key=Registry.CurrentUser.CreateSubKey(RegistryPath);key.SetValue("DisplayName","消息助手 "+VersionLabel+"（待验收）");key.SetValue("DisplayVersion",record.Version);key.SetValue("Publisher","Personal Tools");key.SetValue("InstallLocation",directory);key.SetValue("UninstallString","\""+remove+"\" --uninstall");key.SetValue("NoModify",1);key.SetValue("NoRepair",1);
        using var startup=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true);
        if(startup?.GetValue("WeChatMessageAssistant") is string previous&&previous.StartsWith("\""+Path.GetFullPath(root)+"\\versions\\",StringComparison.OrdinalIgnoreCase)&&previous.EndsWith("\\MessageAssistant.exe\"",StringComparison.OrdinalIgnoreCase))startup.SetValue("WeChatMessageAssistant","\""+exe+"\"");
    }
    private static void RemoveRegistration(){
        using(var registration=Registry.CurrentUser.OpenSubKey(RegistryPath))using(var startup=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true)){
            if(registration?.GetValue("InstallLocation") is string directory&&startup?.GetValue("WeChatMessageAssistant") is string command&&string.Equals(command,"\""+Path.Combine(directory,"MessageAssistant.exe")+"\"",StringComparison.OrdinalIgnoreCase))startup.DeleteValue("WeChatMessageAssistant",false);
        }
        if(File.Exists(Shortcut))File.Delete(Shortcut);Registry.CurrentUser.DeleteSubKeyTree(RegistryPath,false);
    }
}
