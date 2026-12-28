using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace com.hhotatea.avatar_pose_library.editor
{
    public static class AplText
    {
        public const string Pref="me.zois.apl.";
        static readonly Dictionary<string,Dictionary<string,string>> tables=new();
        static string preference;
        public static string Choice
        {
            get=>preference??=EditorPrefs.GetString(Pref+"language","");
            set{preference=value;EditorPrefs.SetString(Pref+"language",value);}
        }

        static string Native()
        {
            var type=typeof(Editor).Assembly.GetType("UnityEditor.LocalizationDatabase");
            var lang=type?.GetProperty("currentEditorLanguage",System.Reflection.BindingFlags.Static|
                System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)?.GetValue(null)?.ToString();
            return lang switch {"Japanese"=>"ja","ChineseSimplified"=>"zh","Chinese"=>"zh",_=>"en"};
        }
        static readonly string native=Native();
        public static string Language=>Choice==""?native:Choice;
        public static string[] Codes {get { Load();return tables.Keys.OrderBy(x=>x).ToArray(); }}
        static void Load()
        {
            if(tables.Count!=0)return;
            var directory=Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AplText).Assembly).resolvedPath,"Editor","Defaults");
            foreach(var file in Directory.GetFiles(directory,"*.apl.txt"))
            {
                var dict=new Dictionary<string,string>();
                foreach(var row in File.ReadLines(file))
                {
                    int split=row.IndexOf('=');
                    if(split>0) dict.Add(row.Substring(0,split),row.Substring(split+1).Replace("\\n","\n").Replace("\\s"," "));
                }
                tables.Add(Path.GetFileName(file).Split('.')[0],dict);
            }
        }
        public static string Raw(string code,string key)
        {
            Load();
            return tables.TryGetValue(code,out var table)&&table.TryGetValue(key,out var text)?text:null;
        }
        public static string In(string code,string key)=>Resolve(code,key,Raw);
        public static string Resolve(string code,string key,Func<string,string,string> lookup)
            =>lookup(code,key)??lookup("en",key)??lookup("zh",key)??key;
        public static string Get(string key,params object[] args)
        {
            string value=In(Language,key);
            return args.Length==0?value:string.Format(value,args);
        }
        // Components saved without a menu language use English.
        public static string Menu(string code,string key)=>In(string.IsNullOrEmpty(code)?"en":code,key);
    }
}
