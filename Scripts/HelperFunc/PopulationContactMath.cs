using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.HelperFunc;

// 纯数值模型。选项 ID、阶层 ID 和类别标志由主线程复制，不读取游戏资产或 Unity 随机数。
// 每人(或背景人口的一名代表)是理念坐标里的一个点(见 IdeologyAxes)：一年里碰到一种理念，偶尔整个转过去，
// 平常只往它挪一点；再加阶层利益、抱团和随机游走，最后按落点重新判地名。碰到谁、改信机会多大沿用原来的口径。
public readonly struct ContactOption
{
    public const int Liberal=1, Labour=2, AgrarianTraditional=4, AgrarianRadical=8,
        Traditional=16, Left=32, Authoritarian=64, Civic=128;
    public readonly int Id, Flags, Count, Organizers;
    public readonly float Movement;
    public readonly IdeologyPoint Anchor;
    public ContactOption(int id,int flags,int count,int organizers,float movement,IdeologyPoint anchor)
    { Id=id;Flags=flags;Count=count;Organizers=organizers;Movement=movement;Anchor=anchor; }
    public bool Has(int flag)=>(Flags & flag)!=0;
}

public readonly struct ContactSubject
{
    public readonly int Class, Current, Age, Group;
    public readonly bool ClassChanged;
    public readonly float Amount;
    public readonly IdeologyPoint Point;
    public ContactSubject(int socialClass,int current,int age,bool changed,IdeologyPoint point,int group=-1,float amount=0)
    { Class=socialClass;Current=current;Age=age;ClassChanged=changed;Group=group;Amount=amount;Point=point; }
}

public struct ContactSettings
{
    public int Foreign, Pressured, Founding, Governing, Conservative, Peasant, Labour, Citizen;
    public bool Empire, ForeignCity, Revolutionary;
    public float Pressure, External, Fatigue, Trend, Liberation, Decay, Prosperity, Industry, Settled,
        Landless, Pluralism, GrowthThreshold, DeclineThreshold;
    // 坐标漂移(见 IdeologyRules)：Mask = 本文化已长出的轴
    public int Mask;
    public float JumpShare, JumpReach, StepScale, MaxStep, Confidence, Cohesion, ClassPull, ClassPullGrievance,
        Noise, NoisePluralism, Spread, Margin, Fade;
    // 时局(见 IdeologyMoodSystem)：只读，几座城共用同一份
    public IdeologyMood[] Moods;
    public float MoodPull, MoodLoosen, MoodJump;
}

public sealed class PopulationContactInput
{
    public readonly ContactOption[] Options;
    public readonly int[] Available, Local;
    public readonly float[,] Affinities;
    public readonly float[] Grievances;
    public readonly IdeologyPoint[] ClassAnchors;
    public readonly ContactSubject[] Subjects;
    public readonly ContactSettings Settings;
    public readonly uint Seed;
    public PopulationContactInput(ContactOption[] options,int[] available,int[] local,float[,] affinities,
        float[] grievances,IdeologyPoint[] classAnchors,ContactSubject[] subjects,ContactSettings settings,uint seed)
    {
        ClassAnchors=(IdeologyPoint[])classAnchors.Clone();
        Options=(ContactOption[])options.Clone();Available=(int[])available.Clone();Local=(int[])local.Clone();
        Affinities=(float[,])affinities.Clone();Grievances=(float[])grievances.Clone();
        Subjects=(ContactSubject[])subjects.Clone();Settings=settings;Seed=seed;
    }
    public PopulationContactInput Copy()=>new(Options,Available,Local,Affinities,Grievances,ClassAnchors,Subjects,Settings,Seed);
}

public struct ContactRandom
{
    private uint _state;
    public ContactRandom(uint seed) { _state=seed==0?1u:seed; }
    public float Value()
    {
        uint x=_state;x^=x<<13;x^=x>>17;x^=x<<5;_state=x;
        return (x >> 8) * (1f / 16777216f);
    }
    public int Range(int min,int max)=>min+(int)(Value()*(max-min));
}

public readonly struct ContactMove
{
    public readonly int Group, Target;
    public readonly float Amount;
    public readonly IdeologyPoint Point;
    public ContactMove(int group,int target,float amount,IdeologyPoint point){Group=group;Target=target;Amount=amount;Point=point;}
}

public sealed class PopulationContactResult
{
    // 每人漂移后的地名和坐标
    public int[] Targets;
    public IdeologyPoint[] Points;
    // 背景代表换了地名：把本组这么多人带到新地名去，坐标是代表的落点
    public ContactMove[] Moves;
    // 每组没换地名的代表合起来让本组重心挪多少(按人数加权)，下标同 Groups
    public IdeologyPoint[] Shifts;
}

public static class PopulationContactMath
{
    private static float Clamp(float v)=>Math.Max(0f,Math.Min(1f,v));
    public static PopulationContactResult Compute(PopulationContactInput input)
    {
        var s=input.Settings;
        int classes=input.Affinities.GetLength(0),n=input.Options.Length;
        var initial=new float[classes,n];var standard=new float[classes,n];
        var response=new float[classes,n];var local=new float[classes,n];
        var liberal=Filter(ContactOption.Liberal);var socialist=Filter(ContactOption.Labour);
        var traditional=Filter(ContactOption.AgrarianTraditional);var radical=Filter(ContactOption.AgrarianRadical);
        var other=Filter(ContactOption.Liberal,true);
        for(int c=0;c<classes;c++)for(int i=0;i<n;i++)
        {
            ContactOption o=input.Options[i];float affinity=input.Affinities[c,i];
            initial[c,i]=Math.Max(1f,affinity+25f);standard[c,i]=Math.Max(1f,affinity+35f);
            float multiplier=1f;
            if((c==s.Peasant||c==s.Labour)&&o.Has(ContactOption.Left))multiplier+=1.5f*input.Grievances[c];
            if(c==s.Citizen&&o.Has(ContactOption.Civic))multiplier+=.8f;
            if(s.Revolutionary&&(c==s.Peasant||c==s.Labour)&&o.Has(ContactOption.Left))multiplier+=2.5f;
            response[c,i]=standard[c,i]*Math.Max(0f,multiplier);
            local[c,i]=o.Count*(.65f+.7f*Clamp((affinity+100f)/200f))+o.Organizers*2f;
        }
        var random=new ContactRandom(input.Seed);
        int groups=0;
        foreach(ContactSubject subject in input.Subjects)groups=Math.Max(groups,subject.Group+1);
        var result=new PopulationContactResult{Targets=new int[input.Subjects.Length],
            Points=new IdeologyPoint[input.Subjects.Length],Shifts=new IdeologyPoint[groups]};
        var staying=new float[groups];
        var moves=new List<ContactMove>();
        // 本文化已流传的地名(判名的候选)
        var places=new PartyIdeology[input.Available.Length];
        for(int i=0;i<places.Length;i++)places[i]=(PartyIdeology)input.Options[input.Available[i]].Id;
        Func<float> gaussian=()=>IdeologyAxes.Gaussian(1f-random.Value(),random.Value());
        float noise=s.Noise+s.NoisePluralism*s.Pluralism;
        bool stirred=s.Moods is {Length:>0};
        float cohesion=s.Cohesion*(1f-s.MoodLoosen*IdeologyAxes.Deepest(s.Moods));
        for(int i=0;i<input.Subjects.Length;i++)
        {
            ContactSubject person=input.Subjects[i];
            int age=person.Age<0?random.Range(16,70):person.Age;
            // 背景代表：从本组重心附近散开的一个人
            IdeologyPoint start=person.Group>=0?IdeologyAxes.Member(person.Point,s.Spread,gaussian,(PartyIdeology)person.Current,places,s.Mask):person.Point;
            IdeologyPoint point=start;
            int target=Decide(person,age,out float chance);
            if(target>=0&&chance>0f)
            {
                IdeologyPoint anchor=input.Options[target].Anchor;
                if(stirred)chance*=Math.Max(.1f,1f+s.MoodJump*IdeologyAxes.MoodAlign(point,input.Options[Index(person.Current)].Anchor,anchor,s.Moods,s.Mask));
                if(random.Value()<chance*s.JumpShare)point=IdeologyAxes.Toward(point,anchor,s.JumpReach,s.Mask);
                else
                {
                    float trust=s.Confidence>0f?Math.Max(0f,1f-IdeologyAxes.MapDistance(point,anchor,s.Mask)/s.Confidence):1f;
                    point=IdeologyAxes.Toward(point,anchor,Math.Min(s.MaxStep,chance*s.StepScale)*trust,s.Mask);
                }
            }
            int home=Index(person.Current);
            if(home>=0)point=IdeologyAxes.Toward(point,input.Options[home].Anchor,cohesion,s.Mask);
            // 时局把人往它的去向带；各人听得进多少不一样
            if(stirred)
            {
                float heed=.4f+1.2f*random.Value();
                foreach(IdeologyMood mood in s.Moods)
                {
                    IdeologyMoodPole pole=IdeologyAxes.PoleFor(point,mood,s.Mask);
                    point=IdeologyAxes.Drift(point,pole,s.MoodPull*mood.Level*heed,s.Mask);
                }
            }
            if(person.Class>=0&&person.Class<classes)
                point=IdeologyAxes.Toward(point,input.ClassAnchors[person.Class],s.ClassPull+s.ClassPullGrievance*input.Grievances[person.Class],s.Mask);
            point=IdeologyAxes.Jitter(point,noise,gaussian,s.Mask);
            // 手上的地名在本地已不流传：逐年有一部分人按落点改叫近旁流传的，不一年全改
            int label=!Available(person.Current)&&random.Value()>=s.Fade?person.Current
                :(int)IdeologyAxes.Relabel(point,(PartyIdeology)person.Current,places,s.Mask,s.Margin);
            if(label!=person.Current)point=IdeologyAxes.Settle(point,(PartyIdeology)label,s.Mask);
            result.Targets[i]=label;result.Points[i]=point;
            if(person.Group<0)continue;
            if(label!=person.Current)moves.Add(new ContactMove(person.Group,label,person.Amount,point));
            else {result.Shifts[person.Group]+=(point-start)*person.Amount;staying[person.Group]+=person.Amount;}
        }
        for(int g=0;g<groups;g++)if(staying[g]>0f)result.Shifts[g]*=1f/staying[g];
        result.Moves=moves.ToArray();return result;

        int[] Filter(int flag,bool invert=false)
        {
            var choices=new List<int>();foreach(int i in input.Available)
                if(input.Options[i].Has(flag)!=invert)choices.Add(i);
            return choices.ToArray();
        }
        int Pick(int[] choices,float[,] weights,int c,bool localSum=false)
        {
            if(choices.Length==0)return s.Conservative;
            float total=0f;
            if(localSum){foreach(int i in choices)total+=weights[c,i];}
            else{double sum=0;foreach(int i in choices)sum+=weights[c,i];total=(float)sum;}
            float roll=random.Value()*total;
            foreach(int i in choices)if((roll-=weights[c,i])<=0f)return input.Options[i].Id;
            return input.Options[choices[localSum?0:choices.Length-1]].Id;
        }
        int Index(int id){for(int i=0;i<n;i++)if(input.Options[i].Id==id)return i;return -1;}
        bool Available(int id){foreach(int i in input.Available)if(input.Options[i].Id==id)return true;return false;}
        // 这一年碰到哪种理念(返回选项下标)、改信它的机会有多大；碰到自己信的那种只是抱团(chance=0)
        int Decide(ContactSubject person,int age,out float chance)
        {
            chance=0f;
            int c=person.Class,current=person.Current;
            if(c<0||c>=classes||Index(current)<0)return -1;
            float grievance=input.Grievances[c],contact=random.Value();
            bool classResponse=random.Value()<.15f+.25f*grievance;
            int target=classResponse?Pick(input.Available,response,c)
                :contact<.15f?Pick(input.Available,initial,c)
                :contact<.3f?(s.Pressured>=0&&Available(s.Pressured)&&contact<.24f?s.Pressured
                    :Available(s.Foreign)?s.Foreign:Pick(input.Available,initial,c))
                :s.Liberation>0f&&random.Value()<.5f*s.Liberation?Pick(input.Available,initial,c)
                :input.Local.Length==0?Pick(input.Available,initial,c):Pick(input.Local,local,c,true);
            if(other.Length>0&&random.Value()<s.Pluralism*.25f)target=input.Options[other[random.Range(0,other.Length)]].Id;
            else if(liberal.Length>0&&random.Value()<s.Prosperity*.2f)target=Pick(liberal,standard,c);
            else if(socialist.Length>0&&random.Value()<s.Industry*.2f)target=Pick(socialist,standard,c);
            else if(radical.Length>0&&random.Value()<s.Landless*.2f)target=Pick(radical,standard,c);
            else if(traditional.Length>0&&random.Value()<s.Settled*.15f*(1f-s.Decay))target=Pick(traditional,standard,c);
            if(current==target)return Index(current);
            int ti=Index(target),ci=Index(current);if(ti<0)return -1;
            ContactOption option=input.Options[ti];
            float advantage=Clamp((input.Affinities[c,ti]-input.Affinities[c,ci]+100f)/200f);
            chance=(.003f+.019f*advantage+(s.Governing>=0&&target!=s.Governing?.012f*grievance:0f))*
                (option.Organizers>0?1f+Math.Min(.5f,option.Organizers*.05f):1f);
            if(classResponse)chance+=.012f+.045f*grievance;
            if(person.ClassChanged)chance+=.05f;
            if(s.Revolutionary&&(c==s.Peasant||c==s.Labour)&&option.Has(ContactOption.Left))chance+=.08f;
            chance*=option.Movement;
            if(s.Pressured>=0&&target==s.Pressured)chance*=1f+Math.Min(1f,s.Pressure/50f);
            if(s.Empire&&current==s.Founding&&target!=s.Founding&&
                (s.Pressured>=0&&target==s.Pressured||s.ForeignCity&&target==s.Foreign))chance*=s.External;
            if(age<30)chance*=1.5f*(1f+s.Liberation);else if(age>55)chance*=.6f;
            if(s.Decay>0&&option.Has(ContactOption.Traditional))chance*=1f-s.Decay;
            if(s.Founding>=0&&current==s.Founding&&target!=s.Founding)chance*=1f+s.Fatigue/100f;
            if(s.Trend>=s.GrowthThreshold&&option.Has(ContactOption.Liberal))chance*=1.3f;
            else if(s.Trend<=s.DeclineThreshold&&(option.Has(ContactOption.AgrarianRadical)||option.Has(ContactOption.Authoritarian)))chance*=1.4f;
            float factor=1f;
            if(option.Has(ContactOption.Liberal))factor*=1f+1.5f*s.Prosperity;
            else if(option.Has(ContactOption.Traditional))factor*=1f-.6f*s.Prosperity;
            if(option.Has(ContactOption.Labour))factor*=1f+1.5f*s.Industry;
            if(option.Has(ContactOption.AgrarianTraditional))factor*=1f+s.Settled;
            if(option.Has(ContactOption.AgrarianRadical))factor*=1f+1.5f*s.Landless;
            chance*=factor;
            if(!option.Has(ContactOption.Liberal))chance*=1f+s.Pluralism;
            return ti;
        }
    }
}
