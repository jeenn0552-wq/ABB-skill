using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using ABB.Robotics.RobotStudio;
using ABB.Robotics.RobotStudio.Stations;
using ABB.Robotics.RobotStudio.Stations.Forms;
using ABB.Robotics.Math;
using Math=System.Math;

public static partial class Lab608 {
    static Vector3 V(double[] a){return new Vector3(a[0]/1000,a[1]/1000,a[2]/1000);}
    static bool Aligned(Matrix4 frame,Vector3 pos){
        return frame.Translation.Distance(pos)<.000001 && frame.x.x>.999999 && frame.y.y>.999999 && frame.z.z>.999999;
    }
    static T Data<T>(string name) where T:RsDataDeclaration {
        var t=s.ActiveTask;
        var matches=t.DataDeclarations.ToArray().Where(x=>x.Name==name).ToArray();
        Log("Lookup "+name+": "+String.Join(", ",matches.Select(x=>x.ModuleName+"/"+x.Name+" "+x.DataType)));
        var scoped=t.FindDataDeclarationFromModuleScope(name,p.module) as T;
        var unique=matches.OfType<T>().SingleOrDefault(x=>x.ModuleName==p.module);
        Require(scoped==null || scoped==unique,"Ambiguous data "+name);
        return unique;
    }
    static async Task Sync(){
        var task=s.ActiveTask;
        // Let the editor handle queued notifications. Validate actual declarations below.
        await Task.Yield();
        Active();
        bool restored=false;
        foreach(string name in rim?new[]{p.tool}:new[]{p.tool,"wobjSrc","wobjDst"}){
            for(int attempt=1;attempt<=3;attempt++){
                Active();
                bool missing=false;
                var logs=new List<SyncLogMessage>();
                try {await task.SyncDataAsync(p.module+"/"+name,SyncDirection.ToStation,logs);}
                catch(Exception e){
                    if(restored || attempt==3 ||
                       e.ToString().IndexOf("Missing DomDocument",StringComparison.OrdinalIgnoreCase)<0)throw;
                    missing=true;
                } finally {
                    foreach(var msg in logs){
                        var args=msg.StringArguments==null?new string[0]:msg.StringArguments.Cast<string>().ToArray();
                        Log("Sync "+name+" attempt="+attempt+" severity="+msg.Severity+" id="+msg.Id+" args="+json.Serialize(args));
                    }
                }
                Active();
                if(missing){
                    restored=true;
                    Log("RapidSync Missing DomDocument. Synchronizing from matching file once.");
                    var result=await task.SynchronizeModuleFileAsync(Path.Combine(src,"Practice.mod"),SyncDirection.ToStation,new string[0]);
                    Require(result!=null && result.Success,"RapidSync module fallback failed");
                    continue;
                }
                if(task.DataDeclarations.ToArray().Any(d=>d.ModuleName==p.module && d.Name==name))break;
                Require(attempt<3,"Missing station declaration "+p.module+"/"+name);
                Log("Declaration pending "+name+" attempt="+attempt);
                await Task.Delay(300*attempt);
            }
        }
        var tool=Data<RsToolData>(p.tool);
        Require(tool!=null,"No matching tool in "+p.module);
        task.ActiveTool=tool;
        ValidateData();
    }
    static void ValidateData(){
        var t=s.ActiveTask;
        var tool=t.ActiveTool;
        Require(tool!=null && tool.Name==p.tool && tool.RobotHold &&
                Aligned(tool.Frame.Matrix,new Vector3(0,0,p.tcp/1000)) &&
                Math.Abs(tool.LoadData.Mass-p.load)<.0001 &&
                tool.LoadData.Cog.Distance(new Vector3(0,0,p.cog/1000))<.00001,"Tool, TCP or load mismatch");
        if(!rim)foreach(var name in new[]{"wobjSrc","wobjDst"}){
            var w=Data<RsWorkObject>(name);
            Require(w!=null && !w.RobotHold && Aligned(w.UserFrame.Matrix,new Vector3(.34,name=="wobjSrc"?-.42:.16,.12))
                   && Aligned(w.ObjectFrame.Matrix,new Vector3(0,0,0)),"Frame mismatch: "+name);
        }
    }
    static async Task Assemble(){
        await Sync();
        // Do not infer robconf by rounding axes or parsing log lines.
        foreach(var pos in p.start.Concat(p.drops))
            foreach(var h in new[]{0.0,p.lift}){
                var b=new Matrix4(V(pos)+new Vector3(0,0,h/1000),new Vector3(0,Math.PI,0));
                var q=await arm.CalculateInverseKinematicsAsync(b,s.ActiveTask.ActiveTool.Frame.Matrix,false);
                Require(q!=null && q.Length>=6 && !q.Any(x=>double.IsNaN(x)||double.IsInfinity(x)),"IK failed "+b);
                Log("IK "+b.Translation+" deg="+String.Join(",",q.Take(6).Select(x=>(x*180/Math.PI).ToString("F3"))));
            }
        Active();
        sc=new SmartComponent{Name=p.sc};
        s.GraphicComponents.Add(sc);
        foreach(var entry in p.io){
            var name=entry.Key;
            bool output=entry.Value=="DO";
            sc.IOSignals.Add(new IOSignal(name,output?IOSignalType.DigitalInput:IOSignalType.DigitalOutput));
            s.Connections.Add(output?new IOConnection(vc,name,sc,name):new IOConnection(sc,name,vc,name));
        }
        Require(arm.AttachToFlange(sc,true,Matrix4.Identity),"Attach to flange failed");
#if PALLET
        PalletModel.Add(s,sc);
#else
        RackModel.Add(s,sc);
#endif
        var dll=new Asset{Name=p.motion+".dll"};
        dll.SetData(File.ReadAllBytes(Path.Combine(bin,dll.Name)));
        sc.Assets.Add(dll);
        sc.CodeBehindLocation=p.code+","+dll.Name;
        Log("Initialize embedded "+sc.CodeBehindLocation);
        sc.InitializeCodeBehind();
        Require(sc.StateCache.ContainsKey("init"),"Component not initialized. Check verification dialog.");
        sc.CanBeSimulated=true;
        var objs=Simulator.ActiveConfiguration.SimulatedObjects;
        foreach(var o in new ProjectObject[]{sc,vc})if(!objs.Cast<ProjectObject>().Contains(o))objs.Add(o);
        var cs=new CollisionSet{Name="Arm_vs_equipment"};
        s.CollisionSets.Add(cs);
        cs.FirstGroup.Add(arm);
        cs.FirstGroup.Add(sc);
        foreach(GraphicComponent g in s.GraphicComponents)
            if(g.Name=="Table" || g.Name.StartsWith("Tray_") || g.Name.StartsWith("Rack_") ||
               g.Name.StartsWith("Sort_") || g.Name.StartsWith("Gate_") || g.Name.StartsWith("Rod_"))cs.SecondGroup.Add(g);
        cs.Active=true;cs.Highlight=true;
        ValidateStation();
    }
    static string CollisionPairs(CollisionSet cs){
        var pairs=new List<string>();
        foreach(GraphicComponent a in cs.FirstGroup)
            foreach(GraphicComponent b in cs.SecondGroup)
                if(CollisionDetector.CheckCollision(a,b,0)==CollisionType.Collision)pairs.Add(a.Name+"/"+b.Name);
        return String.Join(", ",pairs);
    }
    static void ValidateStation(){
        Active();ValidateData();
        var objects=Simulator.ActiveConfiguration.SimulatedObjects.Cast<ProjectObject>().ToList();
        Require(sc.CanBeSimulated && sc.CodeBehindLocation==p.code+","+p.motion+".dll" &&
            objects.Contains(sc) && objects.Contains(vc) && s.Connections.Count==p.io.Count,"Simulation configuration mismatch");
        var cs=s.CollisionSets[0];
        Require(cs.Active && cs.FirstGroup.Contains(arm) && cs.FirstGroup.Contains(sc) &&
                cs.SecondGroup.Contains(s.GraphicComponents["Table"]) && cs.SecondGroup.Count==(rim?18:3),"Collision group mismatch");
        CollisionDetector.CheckCollisions(cs);
        if(cs.GetCurrentState()==CollisionType.Collision)throw new InvalidOperationException("Initial collision "+CollisionPairs(cs));
        for(int i=0;i<p.n;i++)Require(s.GraphicComponents[p.part+(i+1)].Transform.GlobalMatrix.Translation.Distance(V(p.start[i]))<.0001,"Station not reset");
        var g=GraphicControl.ActiveGraphicControl;
        g.ShowFloor=false;g.ShowUCSGrid=false;
        g.LookAt=rim?new Vector3(.318,.21,.367):new Vector3(.30,0,.38);
        g.LookFrom=rim?new Vector3(3.98,-1.24,3.06):new Vector3(2.45,-1.65,1.75);
        Log("Validated "+p.tool+" tcp="+p.tcp+"mm, "+s.Connections.Count+" wires, collision group 2 x "+cs.SecondGroup.Count);
    }
    static void Shot(string tag){
        using(var bmp=GraphicControl.ActiveGraphicControl.ScreenShot(1160,900))
            bmp.Save(Path.Combine(work,tag+".png"),System.Drawing.Imaging.ImageFormat.Png);
    }
}
