using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

// UT4 build 3525360. Checkpoints contain object names, but the per-hit RPCs
// live in the recorded packets. MatchDetails supplies all eight bit alignments.
internal sealed class ShockCombos {
    internal const int Version=1;
    struct Damage {
        public long Offset;
        public int Pawn,Type;
    }
    readonly Dictionary<int,int> players=new Dictionary<int,int>();
    readonly HashSet<int> comboTypes=new HashSet<int>();
    readonly List<Damage> hits=new List<Damage>();
    bool unsupported;

    // A replay property is a packed handle, a packed bit count and a value.
    // NetGUIDs use seven data bits per byte, low bit set for continuation.
    static int Guid(byte[] a,int start,int end) {
        if(start<0 || end>a.Length || end<=start || end-start>4) return 0;
        int value=0;
        for(int p=start;p<end;p++) {
            if((a[p]&1)!=(p+1<end?1:0)) return 0;
            value|=(a[p]>>1)<<((p-start)*7);
        }
        return value;
    }
    static int Reference(byte[] a,ref int p,int handle) {
        if(p+2>a.Length || a[p++]!=handle) return 0;
        int length=a[p++];
        if((length&15)!=0) return 0;
        int start=p;
        p+=length>>4;
        int id=Guid(a,start,p);
        // Dynamic actors are even, static damage classes odd.
        return (id&1)==(handle==10?1:0)?id:0;
    }
    internal void Spawn(byte[] a,int p) {
        // Character initial properties: Instigator (self), PlayerState,
        // Controller and the next property. PlayerState survives respawns.
        int pawn=Reference(a,ref p,30);
        if(pawn==0) return;
        int player=Reference(a,ref p,32);
        if(player==0 || Reference(a,ref p,36)==0 || p>=a.Length || a[p]!=38) return;
        int previous;
        if(players.TryGetValue(pawn,out previous) && previous!=player) player=0;
        players[pawn]=player;
    }
    internal void Hit(byte[] a,int p,long offset) {
        // DemoNotifyCausedHit: InstigatorPawn, HitPawn, AppliedDamage,
        // optional FVector momentum, damage class and optional armor flag.
        int start=p;
        int pawn=Reference(a,ref p,2);
        if(pawn==0) return;
        int victim=Reference(a,ref p,4);
        if(victim==0 || victim==pawn || p+5>a.Length || a[p]!=6 || a[p+1]!=16 || a[p+2]==0) return;
        p+=3;
        if(a[p]==8 && a[p+1]==192) p+=14;
        int type=Reference(a,ref p,10);
        if(type==0 || p>=a.Length) return;
        if(a[p]!=0 && !(p+3<=a.Length && a[p]==12 && a[p+1]==2 && (a[p+2]&1)!=0)) return;
        hits.Add(new Damage {Offset=offset+start,Pawn=pawn,Type=type});
    }
    internal void Export(byte[] a,int flags) {
        // A class and its package are exported together on first use:
        // class GUID, flags 5, package GUID, flags 5, null outer, package
        // FString, checksum, class FString. Class IDs differ in every game.
        if(flags<9) return; // partial export at the start of an overlapping block
        int length=BitConverter.ToInt32(a,flags+2);
        int path=flags+6;
        if(length<2 || length>512 || path+length+8>a.Length || a[path+length-1]!=0) return;
        int name=path+length+8;
        int size=BitConverter.ToInt32(a,name-4);
        if(size<3 || size>128 || name+size>a.Length || a[name+size-1]!=0) return;
        string type=Encoding.ASCII.GetString(a,name,size-1);
        if(type!="UTDmg_ShockCombo_C" && type!="BP_ExactComboDeath_C" &&
           !(type.StartsWith("BP_",StringComparison.Ordinal) && type.EndsWith("ComboDamage_C",StringComparison.Ordinal))) return;
        int marker=flags-2;
        while(marker>0 && flags-marker<=5 && a[marker]!=5) marker--;
        if(marker<1 || a[marker]!=5 || (Guid(a,marker+1,flags)&1)==0) {unsupported=true;return;}
        int start=marker-1;
        while(start>0 && marker-start<=4 && (a[start-1]&1)!=0) start--;
        int id=Guid(a,start,marker);
        if((id&1)==0) unsupported=true;
        else comboTypes.Add(id);
    }

    static int Packed(BinaryReader reader) {
        int value=0;
        for(int shift=0;shift<28;shift+=7) {
            int b=reader.ReadByte();
            value|=(b>>1)<<shift;
            if((b&1)==0) return value;
        }
        throw new InvalidDataException();
    }
    static void Skip(BinaryReader reader,int length,byte[] buffer) {
        while(length>0) {
            int n=reader.Read(buffer,0,Math.Min(length,buffer.Length));
            if(n==0) throw new EndOfStreamException();
            length-=n;
        }
    }
    internal int? Maximum(Stream input,CancellationToken token) {
        if(unsupported || hits.Count==0) return null;
        hits.RemoveAll(hit=>!comboTypes.Contains(hit.Type));
        hits.Sort((a,b)=>a.Offset.CompareTo(b.Offset));
        var counts=new Dictionary<int,int>();
        var seen=new HashSet<int>();
        int next=0,max=0;
        // Walk frame envelopes without decoding the packets again. One blast
        // can damage several pawns and can span packets in the same frame.
        // This also collapses duplicate hits from the overlapping scan blocks.
        input.Position=0;
        var buffer=new byte[8192];
        long length=input.Length;
        try {
            using(var reader=new BinaryReader(input,Encoding.ASCII,true)) {
                while(input.Position<length) {
                    token.ThrowIfCancellationRequested();
                    if(reader.ReadInt32()!=0) return null; // level index
                    reader.ReadSingle(); // demo time
                    if(Packed(reader)!=0) return null; // unsupported streaming levels
                    int bits;
                    while((bits=Packed(reader))!=0) {
                        Packed(reader); // external data owner
                        Skip(reader,(bits+7)/8,buffer);
                    }
                    seen.Clear();
                    int bytes;
                    while((bytes=reader.ReadInt32())!=0) {
                        if(bytes<0 || bytes>65536) return null;
                        long start=input.Position;
                        Skip(reader,bytes,buffer);
                        while(next<hits.Count && hits[next].Offset<start+bytes) {
                            Damage hit=hits[next++];
                            int player;
                            if(hit.Offset<start || !players.TryGetValue(hit.Pawn,out player) || player==0) return null;
                            if(!seen.Add(player)) continue;
                            int count;
                            counts.TryGetValue(player,out count);
                            counts[player]=count+1;
                            max=Math.Max(max,count+1);
                        }
                    }
                }
            }
        } catch(EndOfStreamException) {return null;}
          catch(InvalidDataException) {return null;}
        if(next!=hits.Count) return null;
        return max;
    }
}
