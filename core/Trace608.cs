using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using ABB.Robotics.RobotStudio.Stations;
using ABB.Robotics.Math;
using Math=System.Math;

public static partial class Lab608 {
    static int Bit(string name){return Convert.ToInt32(sc.IOSignals[name].Value);}
    static double[] MM(Vector3 v){return new[]{v.x*1000,v.y*1000,v.z*1000};}
    static async Task Trace(string stage){
        Active();
        bool miss=stage=="Miss", basic=stage=="Practice", normal=!miss&&!basic;
        var targets=!normal?p.start:(stage=="Reorder"?p.swapped:p.expected);
        var cs=s.CollisionSets[0];
        var pieces=Enumerable.Range(1,p.n).Select(i=>s.GraphicComponents[p.part+i]).ToArray();
        int samples=0, hits=0, grabs=0, drops=0;
        bool shot=false, sawOn=false,held=false, sawReset=false, retracted=false;
        string previous=null, fault=null;
        var trace=new List<string>();
        EventHandler handler=(o,e)=>{
            if(fault!=null)return;
            try {
                samples++;
                CollisionDetector.CheckCollisions(cs);
                if(cs.GetCurrentState()==CollisionType.Collision){
                    hits++;fault="Collision at "+Simulator.CurrentTime+" "+CollisionPairs(cs);return;
                }
                var tcp=(sc.Transform.GlobalMatrix*new Matrix4(new Vector3(0,0,p.tcp/1000))).Translation;
                string io=String.Join(" ",sc.IOSignals.Cast<IOSignal>().Where(x=>Convert.ToInt32(x.Value)!=0).Select(x=>x.Name));
                if(previous!=io){
                    trace.Add(Simulator.CurrentTime+" ms ["+io+"] TCP(m)="+tcp);
                    previous=io;
                }
                if(Bit("doResetCell")==1)sawReset=true;
                if(Bit(p.outputs[1])==1)sawOn=true;
                if(sawOn && Bit(p.outputs[2])==1 && Bit(p.outputs[0])==0)retracted=true;
                bool gripping=Bit(p.outputs[3])==1;
                if(gripping && !held)grabs++;
                if(!gripping && held)drops++;
                held=gripping;
                if(!shot && gripping && pieces[0].Transform.GlobalMatrix.Translation.z*1000 > p.start[0][2]+p.lift*.5){
                    Shot(stage+"_lift");shot=true;
                }
            }catch(Exception ex){fault=ex.ToString();}
        };
        Log("Test "+stage);
        var clock=Stopwatch.StartNew();
        Simulator.Tick+=handler;
        try{
            await Simulator.StartAsync();
            while(Simulator.State!=SimulationState.Stopped){
                if(Station.ActiveStation!=s || s.Irc5Controllers[0]!=vc || new Guid(vc.SystemId)!=id)
                    throw new InvalidOperationException("Simulation target changed");
                if(fault!=null || clock.Elapsed.TotalSeconds>(basic?25:115)){
                    await Simulator.StopAsync();
                    throw new InvalidOperationException(fault??"Wall time exceeded");
                }
                await Task.Delay(45);
            }
        } finally {
            Simulator.Tick-=handler;
            File.WriteAllLines(Path.Combine(work,stage+".trace"),trace);
            Log(stage+" samples="+samples+" collisions="+hits+" grabs="+grabs+" drops="+drops+" fault="+fault);
        }
        Require(fault==null && samples>0 && hits==0 && sawReset,"Trace incomplete: "+fault);
        var positions=pieces.Select(g=>MM(g.Transform.GlobalMatrix.Translation)).ToArray();
        var ms=Simulator.CurrentTime;
        int completed;
        bool failed=false;
        int[] bits;
        double[] joints;
        using(var pc=Connect()){
            var task=pc.Rapid.GetTask("T_ROB1");
            completed=Convert.ToInt32(task.GetRapidData(p.module,"completed").Value.ToString());
            if(!basic)failed=bool.Parse(task.GetRapidData(p.module,"pickFailed").Value.ToString());
            bits=p.outputs.Select(n=>Convert.ToInt32(pc.IOSystem.GetSignal(n).Value)).ToArray();
            var q=task.GetJointTarget().RobAx;
            joints=new double[]{q.Rax_1,q.Rax_2,q.Rax_3,q.Rax_4,q.Rax_5,q.Rax_6};
        }
        var data=new {stage, id, vcPath, ms, samples, hits, grabs, drops, sawReset, sawOn, retracted, shot,
            completed, failed, bits, positions, joints, stopped=Simulator.State==SimulationState.Stopped};
        Log(json.Serialize(data));
        File.WriteAllText(Path.Combine(work,stage+".json"),json.Serialize(data));
        Require(ms>0 && completed==(normal?p.n:0) && failed==miss,"Unexpected counter or timeout flag");
        Require(bits[0]==0 && bits[1]==0 && bits[2]==1 && bits[3]==0 && bits[4]==(normal?1:0),"Final I/O mismatch");
        Require(grabs==completed && drops==completed && sawOn==!basic && retracted==!basic,"Wrong pickup/release sequence");
        for(int i=0;i<p.n;i++)Require(V(positions[i]).Distance(V(targets[i]))<=.0005,"Wrong final slot: "+(i+1));
        if(!basic)Require(joints.Length==6 && p.home.Length==6 &&
                joints.Zip(p.home,(a,b)=>Math.Abs(a-b)).All(d=>d<.1),"Home mismatch "+stage);
        if(normal){
            Require(shot,"Missing lift");
            Shot(stage+"_done");
        }
        Log("PASS "+stage);
    }
}
