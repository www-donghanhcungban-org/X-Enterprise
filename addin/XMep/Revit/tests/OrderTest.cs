using XMEP.Core.HinhHoc;
using XMEP.Core.KhoiLuong;
using System;
using System.Linq;
using System.Collections.Generic;
class OrderTest {
 static int Main(){
 RulesTest.Run();
 var slot = new XMEP.PreviewSlot();
 var now = DateTime.UtcNow;
 string Issue() => slot.Issue("doc", "duct", 1, now);
 var first = Issue();
 if (slot.Consume(first,"doc","duct",1,now,"XMEP_CheckDuct"))
  throw new Exception("Preview accepted a different command");
 first = Issue();
 if (!slot.Consume(first,"doc","duct",1,now) || slot.Consume(first,"doc","duct",1,now) ||
     slot.Consume(Issue(),"other","duct",1,now) || slot.Consume(Issue(),"doc","other",1,now) ||
     slot.Consume(Issue(),"doc","duct",2,now) || slot.Consume(Issue(),"doc","duct",1,now.AddMinutes(10)))
  throw new Exception("Unsafe preview binding");
 first = Issue();
 slot.Clear();
 if (slot.Consume(first,"doc","duct",1,now)) throw new Exception("Preview survived model change");
 var session = new XMEP.ActiveSession<string>();
 var original = session.Resolve(new string('a', 2), _ => true);
 if (original == null || session.Resolve(new string('a', 2), _ => true) != original)
  throw new Exception("Equivalent document wrappers lost their session");
 var switched = session.Resolve("bb", _ => true);
 var reopened = session.Resolve("bb", _ => false);
 if (switched == original || reopened == switched || session.Resolve(null, _ => true) != null ||
     session.Resolve("bb", _ => true) == reopened) throw new Exception("Stale document session");
 foreach(var big in new bool?[]{null,true,false}){
 var ns=new List<NutKL>();
 NutKL Node(int id,int width,LoaiNutKL kind=LoaiNutKL.Ong){
 var n=new NutKL{Id=id,UniqueId="id"+id,TenHe="RAD",Loai=kind,HinhOng=HinhCong.ChuNhat,RongMm=width,CaoMm=200,DaiOngMm=1000};ns.Add(n);return n;}
 CongKL P(NutKL n,int x,int y,int dx,int dy,bool side=false,int width=0)=>n.Them(new CongKL{Goc=new Diem3(x,y,0),Huong=new Diem3(dx,dy,0),TrucRong=new Diem3(-dy,dx,0),RongMm=width==0?n.RongMm:width,CaoMm=200,Hinh=HinhCong.ChuNhat,LaThan=side});
 var main=Node(1,800);P(main,0,0,-1,0).HoVatLy=true;P(main,1000,0,1,0).HoVatLy=true;
 for(int i=1;i<=2;i++){
 int x=i*350,w=i*200;
 var tap=Node(10*i,w,LoaiNutKL.Tap);var branch=Node(10*i+1,w);
 NoiKL.Noi(P(main,x,0,0,1,true,w),P(tap,x,0,0,-1));NoiKL.Noi(P(tap,x,150,0,1),P(branch,x,150,0,-1));P(branch,x,1150,0,1).HoVatLy=true;
 }
 var sub=Node(30,125,LoaiNutKL.Tap);var tail=Node(31,125);
 NoiKL.Noi(P(ns.Single(n=>n.Id==11),350,650,-1,0,true,125),P(sub,350,650,1,0));NoiKL.Noi(P(sub,200,650,-1,0),P(tail,200,650,1,0));P(tail,-800,650,-1,0).HoVatLy=true;
 var tc=new TuyChonKL();if(big.HasValue)tc.NhanhLonTruoc=big.Value;
 var m=XepKL.Chay(ns,tc).Muc.Single();
 Console.WriteLine("big="+big+" "+string.Join(" ",m.Dong.Select(d=>d.Cap+"/"+d.Khoi+":"+d.Ma+"@"+string.Join(",",d.Ids))));
 if(!m.Dong.SelectMany(d=>d.Ids).SequenceEqual(big==true?new[]{1L,20,21,10,11,30,31}:new[]{1L,10,11,30,31,20,21})||m.Dong.Skip(1).Any(d=>d.Cap!=2)||m.Dong.First().Cap!=1||m.Khoi.Count!=3||m.Dong.Single(d=>d.Ids.Contains(31)).Khoi!=m.Dong.Single(d=>d.Ids.Contains(11)).Khoi)return 2;
 }
 return 0;}}
