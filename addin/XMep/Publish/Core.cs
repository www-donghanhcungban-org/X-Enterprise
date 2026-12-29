using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace XMEP.Issue {
public static class Rules {
 public static string ProductVersion=>typeof(Rules).Assembly.GetName().Version.ToString(3);
 public static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
 public static string Key(string s)=>Regex.Replace(s??"", @"\d+",m=>m.Value.PadLeft(16,'0'));
 public static string Token(string s){
   s=(s??"").Trim();
   Require(Regex.IsMatch(s,@"^[\p{L}\d_-][\p{L}\d_.-]{0,68}$")&&!s.EndsWith(".")&&!Regex.IsMatch(s,@"(?i)^(CON|AUX|PRN|NUL|LPT\d|COM\d)(\.|$)"),"Tên không hợp lệ: "+s);
   return s;
 }
 public static string[] Parse(string[] path){
   var leaf=path.LastOrDefault()??"";
   var m=Regex.Match(leaf,@"(?i)^(?:\d+\.|TẦNG\s*|TANG[_ ]*|T)(\d{1,2})[\s_-]+(.+)$");
   if(!m.Success||path.Length<2)return null;
   var b=Regex.Replace(path[path.Length-2],@"^[A-Za-z]\.\s*","").Split('.')[0].Trim();
   return new[]{b,int.Parse(m.Groups[1].Value).ToString("00"),Regex.Replace(m.Groups[2].Value.Trim(),@"\s+","_")};
 }
 public static string Root(string project,DateTime date,string rev)=>Token(project)+"_"+date.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)+"_REV"+Token(rev);
 public static string Relative(string block,string level,string system,string rev,string kind){
   Require(kind=="PDF"||kind=="DWG","Định dạng lạ");
   return Path.Combine(Token(block),"TANG_"+Token(level),kind,block+"_T"+level+"_"+Token(system)+"_REV"+Token(rev)+"."+kind.ToLowerInvariant());
 }
 public static bool Retry(Action<int> run,Action<string> report){
   try{run(0);return true;}
   catch(Exception e){report("Lỗi · "+e.GetBaseException().Message);}
   return false;
 }
 public static void Publish(string staged,string target){
   Require(!Directory.Exists(target)&&!File.Exists(target),"Đã có bộ hồ sơ cùng tên. Chọn thư mục khác.");
   Directory.Move(staged,target);
 }
}
}
