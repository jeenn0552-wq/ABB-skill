using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ABB.Robotics.RobotStudio;
using ABB.Robotics.RobotStudio.Environment;
using ABB.Robotics.RobotStudio.Stations;
using ABB.Robotics.RobotStudio.Stations.Forms;
using ABB.Robotics.Math;
using RobotStudio.Services.Systems;
using RobotStudio.Services.Systems.TemplateSystems;
using RobotStudio.Services.Systems.SystemBuilder;
using C=ABB.Robotics.Controllers;
using R=ABB.Robotics.Controllers.RapidDomain;
using Task=System.Threading.Tasks.Task;

// Loaded for one explicit job only. No global registration and no code mailbox.
public static partial class Lab608 {
    public class Plan {
        public string profile, version, robot, module, vc, sc, tool, part, cfg, motion, stem, code;
        public double tcp, load, cog, lift;
        public int n;
        public Dictionary<string,string> io;
        public double[][] start, drops, expected, swapped;
        public double[] home;
        public string[] outputs;
        public int[] order, alternate;
    }
    static readonly string bin=Path.GetDirectoryName(typeof(Lab608).Assembly.Location);
    static readonly string src=Directory.GetParent(bin).FullName;
    static readonly JavaScriptSerializer json=new JavaScriptSerializer();
    static string work, dest, vcPath;
    static Plan p;
    static Station s;
    static RsIrc5Controller vc;
    static Mechanism arm;
    static SmartComponent sc;
    static Guid id;
    static bool rim;
    static System.Windows.Forms.Timer timer;
    static void Require(bool ok,string msg){if(!ok)throw new InvalidOperationException(msg);}
    static void Log(string msg) {
        File.AppendAllText(Path.Combine(work,"run.log"),DateTime.Now.ToString("HH:mm:ss")+" "+msg+Environment.NewLine);
    }
    static string Full(string path){return Path.GetFullPath(path).TrimEnd('\\');}
    static bool Same(string a,string b){return String.Equals(Full(a),Full(b),StringComparison.OrdinalIgnoreCase);}
    static void Active(){
        Require(s!=null && s==Station.ActiveStation && s.Irc5Controllers.Count==1 &&
                s.Irc5Controllers[0]==vc && Same(vc.SystemPath,vcPath) && vc.SystemState==SystemState.Started &&
                id!=Guid.Empty && new Guid(vc.SystemId)==id && s.ActiveTask!=null &&
                s.ActiveTask.Name=="T_ROB1" && arm.Task==s.ActiveTask,"Station/VC identity changed");
    }
    static async Task Wait(Func<bool> condition,int seconds,string msg){
        var clock=Stopwatch.StartNew();
        while(!condition()){
            if(clock.Elapsed.TotalSeconds>seconds)throw new TimeoutException(msg);
            await Task.Delay(200);
        }
    }
    static C.Controller Connect(){
        Active();
        var info=new C.Discovery.NetworkScanner().Find(id);
        Require(info!=null && info.IsVirtual && info.SystemId==id && info.SystemName==p.vc,"Wrong virtual system");
        var pc=C.ControllerFactory.CreateFrom(info);
        try {
            pc.Logon(C.UserInfo.DefaultUser);
            Require(pc.IsVirtual && pc.Rapid.ExecutionStatus==R.ExecutionStatus.Stopped &&
                    pc.OperatingMode==C.ControllerOperatingMode.Auto,"Expected stopped virtual controller in auto");
            return pc;
        } catch {pc.Dispose();throw;}
    }
    static async Task Bind(Station station,string path,bool requireIO) {
        s=station; vc=s.Irc5Controllers[0]; vcPath=path;
        arm=s.GraphicComponents.Cast<GraphicComponent>().OfType<Mechanism>().Single();
        Require(arm.ModelName=="IRB1200_5_90" && Same(vc.SystemPath,path),"Unexpected VC path or robot model");
        await Wait(()=>vc.SystemState==SystemState.Started && !string.IsNullOrEmpty(vc.SystemId)
                  && s.ActiveTask!=null && s.ActiveTask.Name=="T_ROB1" && arm.Task==s.ActiveTask,90,"VC start");
        id=new Guid(vc.SystemId);
        var clock=Stopwatch.StartNew();
        while(true){
            Active();
            try{
                using(var pc=Connect()){
                    if(requireIO) {
                        var names=pc.IOSystem.GetSignals(C.IOSystemDomain.IOFilterTypes.All).Cast<C.IOSystemDomain.Signal>().Select(z=>z.Name).ToList();
                        Require(p.io.Keys.All(n=>names.Contains(n)),"I/O not ready");
                    }
                    Log("VC "+id+" "+vcPath+" "+pc.State+" "+pc.Rapid.ExecutionStatus);
                    return;
                }
            }catch(Exception ex){
                if(clock.Elapsed.TotalSeconds>45)throw;
                if(clock.Elapsed.TotalSeconds<1) Log("VC connecting: "+ex.Message.Split('\n')[0]);
            }
            await Task.Delay(500);
        }
    }
    static void Check(string stage, bool load, bool replace){
        using(var pc=Connect()){
            var task=pc.Rapid.GetTask("T_ROB1");
            using(C.Mastership.Request(pc.Rapid)){
                if(load){
                    if(replace)Require(task.GetModules().Any(m=>m.Name==p.module),"Not our exercise module");
                    var ok=task.LoadModuleFromFile(Path.Combine(src,stage+".mod"),replace?R.RapidLoadMode.Replace:R.RapidLoadMode.Add);
                    Require(ok,"Load failed "+stage);
                }
                var check=task.CheckProgram();
                Require(check.Errors.Count==0,"CheckProgram "+stage+" "+String.Join(", ",check.Errors.Select(e=>e.ModuleName+" line "+e.Line+" col "+e.Column)));
                Require(task.GetModules().Any(m=>m.Name==p.module),"Missing exercise module");
                task.ResetProgramPointer();
            }
            Log(stage+" CheckProgram=0");
        }
    }
    static async Task Shell(){
        Require(Station.ActiveStation==null,"A user station is open");
        await Wait(()=>UIEnvironment.MainWindow!=null && CommandBarButton.FromID("FileNewEmptyStation")!=null,30,"RS shell");
        Require(Station.ActiveStation==null,"Station changed while waiting for shell");
        CommandBarButton.FromID("FileNewEmptyStation").Execute();
        await Wait(()=>Station.ActiveStation!=null && GraphicControl.ActiveGraphicControl!=null,45,"Graphic window");
        var fresh=Station.ActiveStation;
        Require(fresh.GraphicComponents.Count==0 && fresh.Irc5Controllers.Count==0,"Not a fresh station");
        s=fresh;
        ownedShell=fresh;
        initialFile=fresh.FileInfo==null?null:fresh.FileInfo.FullName;
    }
    static async Task Build(){
        await Shell();
        string lib=Path.Combine(Directory.GetParent(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)).FullName,"ABB Library","Robots",p.robot+".rslib");
        string system=Path.Combine(work,"systems",p.vc);
        Directory.CreateDirectory(Path.GetDirectoryName(system));
        Require(!Directory.Exists(system),"Refuse to reuse VC directory");
        var rw=(await RobotWareHelper.GetRobotWaresAsync()).First(x=>x.IsGandalf && x.Version.ToString().StartsWith("6.08"));
        var tpl=(TemplateSystemGandalf)TemplateSystems.GetCompatibleTemplates(rw).SelectMany(g=>g.Systems)
             .Single(x=>x.Caption=="IRB 1200 5kg 0.9m");
        var language=tpl.Options.Single(o=>o.OptionID.StartsWith("abb.robotics.robotware.languages."));
        language.OptionID="abb.robotics.robotware.languages.chinese";
        Log("SystemBuilder "+rw+" "+tpl.Caption);
        await new SystemBuilderGandalf().CreateSystemFromTemplateAsync(tpl,system,rw,null);
        string xml=File.ReadAllText(Path.Combine(system,"system.xml"));
        Require(xml.Contains("Chinese") && !xml.Contains("descr=\"English\"") && xml.Contains("IRB 1200-5/0.9 Type B"),"Template mismatch");
        Require(s==Station.ActiveStation && s.Irc5Controllers.Count==0 && s.GraphicComponents.Count==0,"Station changed");
        arm=(Mechanism)GraphicComponentLibrary.Load(lib,true).RootComponent.CopyInstance();
        s.GraphicComponents.Add(arm);
        vc=new RsIrc5Controller(system);s.Irc5Controllers.Add(vc);
        Log("Starting "+system);
        var start=vc.StartAsync(VirtualControllerRestartMode.WarmStart,new[]{arm});
        Require(await Task.WhenAny(start,Task.Delay(120000))==start,"VC start timeout");
        await start;
        await Bind(s,system,false);
        using(var pc=Connect()){
            using(C.Mastership.Request(pc.Configuration))
                pc.Configuration.Load(Path.Combine(src,p.cfg),C.ConfigurationDomain.LoadMode.Add);
            using(C.Mastership.Request(pc))pc.Restart();
        }
        Log("Restart requested, waiting for IO");
        await Wait(()=>vc.SystemState!=SystemState.Started,35,"Restart transition");
        await Bind(s,system,true);
        Check("Practice",true,false);
        await Assemble();
        Shot("Initial");
        foreach(string stage in new[]{"Practice","Demo"}){
            if(stage=="Demo")Check(stage,true,true);
            Active();
            string name=Path.Combine(dest,p.stem+"_"+stage);
            Require(!File.Exists(name+".rsstn")&&!File.Exists(name+".rspag"),"Pack target exists");
            s.SaveAs(name+".rsstn");
            var result=StationServices.PackAndGo(s,name+".rspag",PackAndGoLibraryCopyOptions.Copy,true,true,false);
            Require(result!=null && result.Success,"Pack failed "+(result==null?"null":result.Reason.ToString()));
            Log("Packed "+stage);
        }
        await Close();
    }
    static async Task Close(){
        Active();
        using(var pc=Connect()){}
        await CloseOwned();
    }
    static Station ownedShell;
    static string initialFile;
    static async Task CloseOwned(){
        var ours=s;
        ours.Close();
        if(ours.ClosingTask!=null)await ours.ClosingTask;
        await Wait(()=>Station.ActiveStation==null,40,"Station close");
        s=null;vc=null;sc=null;ownedShell=null;id=Guid.Empty;
    }
    static async Task<string> CleanupFailedRun(){
        if(Station.ActiveStation==null)return "No test station to close after error";
        if(s==null || Station.ActiveStation!=s)return "Close skipped - unowned active station";
        var state=Simulator.State;
        FailureLog("Cleanup simulation="+state+" bound="+(vc!=null));
        if(state==SimulationState.Running || state==SimulationState.Paused || state==SimulationState.Shutdown)
            return "Close skipped - simulation "+state;
        if(vc==null){
            // Never adopt an arbitrary station seen during an unpack failure.
            var current=s.FileInfo==null?null:s.FileInfo.FullName;
            if(s!=ownedShell || s.Irc5Controllers.Count!=0 || current!=initialFile ||
               (s.GraphicComponents.Count!=0 && !(s.GraphicComponents.Count==1 && s.GraphicComponents[0]==arm)))
                return "Close skipped - unverified shell";
            await CloseOwned();
        }else{
            await Close(); // includes controller, path and stopped RAPID checks
        }
        return "Closed test station after error";
    }
    static void FailureLog(string line){
        try {Log(line);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Signal(string name,string value){
        var path=Path.Combine(work,name);
        File.WriteAllText(path+".tmp",value);
        File.Move(path+".tmp",path);
    }
    static async Task Unpack(string role){
        string dir=Path.Combine(work,"restore_"+role);
        Require(!Directory.Exists(dir),"Refuse to reuse restore directory");
        Directory.CreateDirectory(dir);
        Log("Restoring "+role);
        var r=await StationServices.UnpackAndWorkAsync(Path.Combine(dest,p.stem+"_"+role+".rspag"),dir,null,true,false,true);
        Require(r!=null && r.Success && !r.RestoreFailed,"Restore failed "+(r==null?"null":r.Reason.ToString()));
        await Wait(()=>Station.ActiveStation!=null && Station.ActiveStation.Irc5Controllers.Count==1 && GraphicControl.ActiveGraphicControl!=null,60,"Restored station");
        await Bind(Station.ActiveStation,Path.Combine(dir,"Systems",p.vc),true);
        Require(Same(s.FileInfo.FullName,Path.Combine(dir,"Stations",p.stem+"_"+role+".rsstn")),"Wrong restored station");
        sc=(SmartComponent)s.GraphicComponents[p.sc];
        ValidateStation();
        Check(role,false,false);
    }
    public static void AddinMain(){
        string ticket=Path.Combine(bin,"launch.txt");
        if(!File.Exists(ticket))return;
        string token=File.ReadAllText(ticket).Trim();
        Guid tokenId;
        if(!Guid.TryParseExact(token,"N",out tokenId))return;
        work=Path.Combine(src,"runs",token);
        if(!Directory.Exists(work))return;
        File.Move(ticket,Path.Combine(work,"started.txt"));
        timer=new System.Windows.Forms.Timer{Interval=500};
        timer.Tick+=async(o,e)=>{
            timer.Stop();
            try {
                Log("Lab608 v2.1 PID="+Process.GetCurrentProcess().Id);
                p=json.Deserialize<Plan>(File.ReadAllText(Path.Combine(src,"plan.json")));
                rim=p.profile=="rim3";
                Require(p.version=="2.1" && (rim||p.profile=="pallet2x2"),"Wrong profile");
                string input=File.ReadAllText(Path.Combine(work,"input.txt")).Trim();
                if(input=="build"){
                    dest=Path.Combine(work,"out");
                    Directory.CreateDirectory(dest);
                    await Build();
                } else {
                    dest=Full(input);
                    await Shell();
                }
                await Unpack("Practice");
                await Trace("Practice");
                await Close();
                await Unpack("Demo");
                await Trace("Demo");
                foreach(var test in new[]{"Reorder","Miss"}){
                    Check(test,true,true);
                    await Trace(test);
                }
                Check("Demo",true,true);
                await Close();
                Log("Simulations passed. Archive audit pending.");
                Signal("sim.ok",token);
                return;
            } catch(Exception ex) {
                FailureLog(ex.ToString());
                try {Signal("failed.txt",ex.ToString());}catch(Exception err){FailureLog(err.Message);}
            }
            string status;
            try {status=await CleanupFailedRun();}
            catch(Exception err){status="Close skipped - "+err.Message;}
            FailureLog(status);
            try {Signal("cleanup.txt",token+" "+Process.GetCurrentProcess().Id+" "+status);}
            catch(Exception err){FailureLog(err.Message);}
        };
        timer.Start();
    }
}
