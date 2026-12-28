using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Zois.AvatarPoseLibrary;
using com.hhotatea.avatar_pose_library.model;

namespace com.hhotatea.avatar_pose_library.editor
{
    // The pose area: foldout groups over a virtualized list or grid, with the Project window's size slider.
    public sealed partial class AvatarPoseLibraryEditor
    {
        internal const float HeaderHeight=22, RowHeight=36, Indent=16, FooterHeight=21;
        const float MinHeight=144, MaxHeight=1200, LabelHeight=18, ListZone=.06f;
        static readonly int BrowserHash="APL.Browser".GetHashCode(), ResizeHash="APL.Resize".GetHashCode();

        // Built-in styles only. They are looked up again when the Editor skin changes.
        static class Skin
        {
            static GUISkin source;
            static GUIStyle back, header, selection, label, bold, cell, clipped, status;
            static void Load()
            {
                if(source==GUI.skin && back!=null) return;
                source=GUI.skin;
                GUIStyle Find(string name,GUIStyle fallback)=>source.FindStyle(name)??fallback;
                back=Find("ProjectBrowserIconAreaBg",GUI.skin.box);
                header=new GUIStyle(EditorStyles.toolbar){fixedHeight=0};
                selection=Find("TV Selection",EditorStyles.helpBox);
                label=new GUIStyle(Find("TV Line",EditorStyles.label)){alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
                bold=new GUIStyle(Find("TV LineBold",EditorStyles.boldLabel)){alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
                cell=Find("ProjectBrowserGridLabel",EditorStyles.miniLabel);
                clipped=new GUIStyle(cell){alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
                status=new GUIStyle(EditorStyles.miniLabel){alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
            }
            internal static GUIStyle Back { get { Load(); return back; } }
            internal static GUIStyle Header { get { Load(); return header; } }
            internal static GUIStyle Selection { get { Load(); return selection; } }
            internal static GUIStyle Label { get { Load(); return label; } }
            internal static GUIStyle Bold { get { Load(); return bold; } }
            internal static GUIStyle Cell { get { Load(); return cell; } }
            internal static GUIStyle Clipped { get { Load(); return clipped; } }
            internal static GUIStyle Status { get { Load(); return status; } }
            internal static Texture Warning => EditorGUIUtility.IconContent("console.warnicon.sml").image;
            internal static Texture Error => EditorGUIUtility.IconContent("console.erroricon.sml").image;
        }

        // 0 is the list. Everything above it is a grid whose icons grow with the slider.
        float zoom=.4f;
        internal bool grid
        {
            get => zoom>0;
            set => zoom=value?(zoom>0?zoom:.4f):0;
        }
        float IconSize => 44+zoom*100;

        readonly List<(int start,int count,float y,float height)> lines=new();
        int columns=1, layoutVersion=-1, cursor=-1, reveal=-1, pressed=-1;
        float layoutZoom=-1, layoutWidth=-1, total, height;
        bool dragging, dropping;
        Vector2 pointer, pressedAt;
        double lastDrag;

        float Cell => grid?(layoutWidth-Indent)/columns:layoutWidth-Indent;

        void LayoutRows(float width)
        {
            if(width==layoutWidth && layoutVersion==version && layoutZoom==zoom) return;
            layoutWidth=width;
            layoutVersion=version;
            layoutZoom=zoom;
            columns=grid?Math.Max(1,(int)((width-Indent)/(IconSize+10))):1;
            lines.Clear();
            total=0;
            for(int i=0;i<rows.Count;)
            {
                bool header=rows[i].pose==null;
                int n=1;
                if(!header) while(n<columns && i+n<rows.Count && rows[i+n].pose!=null) n++;
                float h=header?HeaderHeight:grid?IconSize+LabelHeight+6:RowHeight;
                lines.Add((i,n,total,h));
                total+=h;
                i+=n;
            }
        }

        // Leaves room for the scroll bar only when there is one.
        void FitRows(float width)
        {
            LayoutRows(width);
            if(total>height) LayoutRows(width-GUI.skin.verticalScrollbar.fixedWidth);
        }

        // First line that ends below y.
        int LineAt(float y)
        {
            int lo=0,hi=lines.Count;
            while(lo<hi)
            {
                int mid=(lo+hi)/2;
                if(lines[mid].y+lines[mid].height<=y) lo=mid+1;
                else hi=mid;
            }
            return lo;
        }

        Rect ItemRect(int line,int column)=>new(Indent+column*Cell,lines[line].y,Cell,lines[line].height);

        // The header that stays at the top while its poses scroll. The next header pushes it out.
        bool Pinned(out PoseCategory group,out Rect rect)
        {
            group=null;
            rect=default;
            int k=LineAt(scroll.y);
            if(k>=lines.Count || rows[lines[k].start].pose==null) return false;
            group=rows[lines[k].start].group;
            float bottom=scroll.y+HeaderHeight;
            for(int next=k+1;next<lines.Count && lines[next].y<bottom;next++)
                if(rows[lines[next].start].pose==null) {bottom=lines[next].y;break;}
            rect=new Rect(0,bottom-HeaderHeight,layoutWidth,HeaderHeight);
            return true;
        }

        // Row under a point in content space, or -1.
        internal int Hit(Vector2 point)
        {
            if(Pinned(out var group,out var strip) && point.y<strip.yMax)
                return rows.FindIndex(r=>r.pose==null && r.group==group);
            int k=LineAt(point.y);
            if(k>=lines.Count) return -1;
            if(rows[lines[k].start].pose==null) return lines[k].start;
            int column=Math.Max(0,(int)((point.x-Indent)/Cell));
            return column<lines[k].count?lines[k].start+column:-1;
        }

        // Where dragged poses would land: a group, the pose they go before (null for the end) and the mark to draw.
        bool Target(Vector2 point,out PoseCategory group,out PoseEntry before,out Rect mark)
        {
            before=null;
            if(Pinned(out group,out mark) && point.y<mark.yMax) return true;
            int k=LineAt(point.y);
            if(k>=lines.Count) return false;
            group=rows[lines[k].start].group;
            if(rows[lines[k].start].pose==null)
            {
                mark=new Rect(0,lines[k].y,layoutWidth,HeaderHeight);
                return true;
            }
            int column=Mathf.Clamp((int)((point.x-Indent)/Cell),0,lines[k].count-1);
            var rect=ItemRect(k,column);
            bool after=grid?point.x>rect.center.x:point.y>rect.center.y;
            mark=grid?new Rect((after?rect.xMax:rect.x)-1,rect.y+2,2,rect.height-4):
                new Rect(rect.x,(after?rect.yMax:rect.y)-1,rect.width,2);
            int index=group.poses.IndexOf(rows[lines[k].start+column].pose)+(after?1:0);
            while(index<group.poses.Count && selected.Contains(group.poses[index])) index++;
            if(index<group.poses.Count) before=group.poses[index];
            return true;
        }

        void Browser()
        {
            FitRows(viewport.width>0?viewport.width:EditorGUIUtility.currentViewWidth-24);
            var area=GUILayoutUtility.GetRect(10,Mathf.Min(Mathf.Max(total+HeaderHeight,96),Mathf.Max(height,MinHeight)),GUILayout.ExpandWidth(true));
            var footer=GUILayoutUtility.GetRect(10,FooterHeight,GUILayout.ExpandWidth(true));
            int id=GUIUtility.GetControlID(BrowserHash,FocusType.Keyboard,area);
            var input=Event.current;
            if(input.type!=EventType.Layout)
            {
                if(viewport.width!=area.width) Repaint();
                viewport=area;
                FitRows(area.width);
                if(focus!=null)
                {
                    scroll.y=lines.FirstOrDefault(l=>rows[l.start].group==focus).y;
                    focus=null;
                }
                if(reveal>=0) Reveal(area.height);
                scroll.y=Mathf.Clamp(scroll.y,0,Mathf.Max(0,total-area.height));
                if(input.type==EventType.Repaint) Skin.Back.Draw(area,false,false,false,false);
                AutoScroll(area);
                BrowserInput(area,id);
            }
            scroll=GUI.BeginScrollView(area,scroll,new Rect(0,0,layoutWidth,total),false,false);
            if(input.type==EventType.Repaint) Paint(area,GUIUtility.keyboardControl==id);
            GUI.EndScrollView();
            if(dragging && input.type==EventType.Repaint)
                EditorStyles.helpBox.Draw(new Rect(pointer.x+14,pointer.y+10,118,20),
                    new GUIContent(AplText.Get("AvatarPoseLibraryEditor1",selected.Count)),false,false,false,false);
            Footer(footer);
        }

        void Reveal(float view)
        {
            int k=lines.FindIndex(l=>reveal>=l.start && reveal<l.start+l.count);
            reveal=-1;
            if(k<0) return;
            float top=lines[k].y-HeaderHeight;
            if(scroll.y>top) scroll.y=top;
            else if(scroll.y<lines[k].y+lines[k].height-view) scroll.y=lines[k].y+lines[k].height-view;
        }

        void AutoScroll(Rect area)
        {
            if(!dragging || Event.current.type!=EventType.Repaint) return;
            double now=EditorApplication.timeSinceStartup;
            float step=360*Mathf.Min(.05f,(float)(now-lastDrag));
            lastDrag=now;
            int direction=pointer.y<area.y+22?-1:pointer.y>area.yMax-22?1:0;
            if(direction==0) return;
            scroll.y=Mathf.Clamp(scroll.y+step*direction,0,Mathf.Max(0,total-area.height));
            Repaint();
        }

        void BrowserInput(Rect area,int id)
        {
            var e=Event.current;
            if(e.isMouse || e.type==EventType.DragUpdated) pointer=e.mousePosition;
            var point=e.mousePosition-area.position+scroll;
            bool inside=new Rect(area.x,area.y,layoutWidth,area.height).Contains(e.mousePosition);
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown when inside && e.button<=1:
                    GUIUtility.keyboardControl=id;
                    int i=Hit(point);
                    if(e.button==1)
                    {
                        // ContextClick follows and opens the menu for this selection.
                        if(i<0) Deselect();
                        else if(rows[i].pose==null) SelectGroup(rows[i].group);
                        else if(!selected.Contains(rows[i].pose)) Select(i,false,false);
                    }
                    else if(i<0) Deselect();
                    else if(rows[i].pose==null)
                    {
                        if(point.x<Indent+2 || e.clickCount==2) Fold(rows[i].group,e.alt);
                        else SelectGroup(rows[i].group);
                    }
                    else if(e.clickCount==2) EditorGUIUtility.PingObject(rows[i].pose.animationClip);
                    else
                    {
                        GUIUtility.hotControl=id;
                        pressed=i;
                        pressedAt=e.mousePosition;
                        if(!selected.Contains(rows[i].pose) || e.shift || EditorGUI.actionKey) Select(i,e.shift,EditorGUI.actionKey);
                    }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl==id:
                    if(!dragging && selected.Count>0 && (e.mousePosition-pressedAt).magnitude>5)
                    {
                        dragging=true;
                        lastDrag=EditorApplication.timeSinceStartup;
                    }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl==id:
                    GUIUtility.hotControl=0;
                    if(dragging)
                    {
                        if(inside && Target(point,out var group,out var before,out _)) Move(group,before);
                    }
                    else if(pressed>=0 && pressed<rows.Count && !e.shift && !EditorGUI.actionKey) Select(pressed,false,false);
                    dragging=false;
                    pressed=-1;
                    e.Use();
                    Repaint();
                    break;
                case EventType.ContextClick when inside:
                    int hit=Hit(point);
                    if(hit>=0) (rows[hit].pose==null?GroupMenu(rows[hit].group):PoseMenu(rows[hit].pose)).ShowAsContext();
                    e.Use();
                    break;
                case EventType.DragUpdated when inside:
                case EventType.DragPerform when inside:
                    Receive(Target(point,out var into,out _,out _)?into:null);
                    break;
                case EventType.KeyDown when dragging && e.keyCode==KeyCode.Escape:
                    GUIUtility.hotControl=0;
                    dragging=false;
                    pressed=-1;
                    e.Use();
                    Repaint();
                    break;
                case EventType.KeyDown when GUIUtility.keyboardControl==id && Step(e.keyCode,out int next):
                    Select(next,e.shift,false);
                    reveal=next;
                    e.Use();
                    Repaint();
                    break;
                case EventType.ValidateCommand when GUIUtility.keyboardControl==id && Command(e.commandName):
                    e.Use();
                    break;
                case EventType.ExecuteCommand when GUIUtility.keyboardControl==id && Command(e.commandName):
                    if(e.commandName=="SelectAll") SelectAll();
                    else Later(DeleteSelection);
                    e.Use();
                    Repaint();
                    break;
            }
            // Delete is claimed even without a pose selection, so the key never reaches the avatar object.
            static bool Command(string name)=>name=="SelectAll" || name=="SoftDelete" || name=="Delete";
        }

        // Drop of assets: into a group, or new groups when there is none under the pointer.
        void Receive(PoseCategory group)
        {
            var e=Event.current;
            DragAndDrop.visualMode=DragAndDropVisualMode.Copy;
            if(e.type==EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                var items=DragAndDrop.objectReferences;
                dropping=false;
                Later(()=>Receive(items,group,false));
            }
            e.Use();
        }

        bool Step(KeyCode key,out int next)
        {
            next=cursor;
            int sign=key==KeyCode.UpArrow || key==KeyCode.LeftArrow?-1:1;
            if(key!=KeyCode.UpArrow && key!=KeyCode.DownArrow && key!=KeyCode.LeftArrow && key!=KeyCode.RightArrow) return false;
            if(cursor<0 || cursor>=rows.Count)
            {
                next=rows.FindIndex(r=>r.pose!=null);
                return next>=0;
            }
            if(key==KeyCode.LeftArrow || key==KeyCode.RightArrow)
            {
                do next+=sign; while(next>=0 && next<rows.Count && rows[next].pose==null);
                return next>=0 && next<rows.Count;
            }
            int k=lines.FindIndex(l=>cursor>=l.start && cursor<l.start+l.count);
            if(k<0) return false;
            int column=cursor-lines[k].start;
            do k+=sign; while(k>=0 && k<lines.Count && rows[lines[k].start].pose==null);
            if(k<0 || k>=lines.Count) return false;
            next=lines[k].start+Math.Min(column,lines[k].count-1);
            return true;
        }

        void Paint(Rect area,bool focused)
        {
            visible=0;
            visiblePoses.Clear();
            var todo=new List<PoseEntry>();
            var avatar=Library.GetComponentInParent<VRCAvatarDescriptor>(true);
            string lens=avatar?JsonUtility.ToJson(DynamicVariables.GetCameraSettings(Data)):"";
            for(int k=LineAt(scroll.y);k<lines.Count && lines[k].y<scroll.y+area.height;k++)
            {
                if(rows[lines[k].start].pose==null)
                {
                    Header(new Rect(0,lines[k].y,layoutWidth,HeaderHeight),rows[lines[k].start].group,focused);
                    continue;
                }
                for(int j=0;j<lines[k].count;j++)
                {
                    var pose=rows[lines[k].start+j].pose;
                    visible++;
                    visiblePoses.Add(pose);
                    if(Item(ItemRect(k,j),pose,avatar,lens,focused)) todo.Add(pose);
                }
            }
            if(Pinned(out var pinned,out var strip)) Header(strip,pinned,focused);
            bool external=dropping && area.Contains(pointer);
            if((dragging || external) && Target(pointer-area.position+scroll,out var group,out _,out var mark))
            {
                if(external && !Mathf.Approximately(mark.height,HeaderHeight))
                {
                    int header=lines.FindIndex(l=>rows[l.start].group==group && rows[l.start].pose==null);
                    mark=new Rect(0,lines[header].y,layoutWidth,HeaderHeight);
                    if(Pinned(out var top,out var fixedStrip) && top==group) mark=fixedStrip;
                }
                if(Mathf.Approximately(mark.height,HeaderHeight)) Outline(mark);
                else EditorGUI.DrawRect(mark,GUI.skin.settings.selectionColor);
            }
            if(todo.Count>0 && !AnimationMode.InAnimationMode() && !EditorApplication.isPlayingOrWillChangePlaymode)
                QueuePreview(todo);
        }

        static void Outline(Rect rect)
        {
            var color=GUI.skin.settings.selectionColor;
            color.a=1;
            EditorGUI.DrawRect(new Rect(rect.x,rect.y,rect.width,2),color);
            EditorGUI.DrawRect(new Rect(rect.x,rect.yMax-2,rect.width,2),color);
            EditorGUI.DrawRect(new Rect(rect.x,rect.y,2,rect.height),color);
            EditorGUI.DrawRect(new Rect(rect.xMax-2,rect.y,2,rect.height),color);
        }

        void Header(Rect rect,PoseCategory group,bool focused)
        {
            bool on=groupOptions && selected.Count==0 && current==group;
            Skin.Header.Draw(rect,false,false,false,false);
            if(on) Skin.Selection.Draw(rect,false,false,true,focused);
            EditorStyles.foldout.Draw(new Rect(rect.x+3,rect.y+2,14,18),GUIContent.none,false,false,query.Length>0 || !collapsed.Contains(group),false);
            var count=new GUIContent(group.poses.Count.ToString());
            float number=Skin.Status.CalcSize(count).x;
            var name=new GUIContent(string.IsNullOrEmpty(group.name)?Strings.NewGroup:group.name);
            float width=Mathf.Min(Skin.Bold.CalcSize(name).x,rect.width-Indent-number-8);
            Skin.Bold.Draw(new Rect(rect.x+Indent,rect.y,width,rect.height),name,false,false,on,focused);
            Skin.Status.Draw(new Rect(rect.x+Indent+width+2,rect.y,number,rect.height),count,false,false,false,false);
        }

        // Draws one pose and reports whether automatic preview should render it.
        bool Item(Rect rect,PoseEntry pose,VRCAvatarDescriptor avatar,string lens,bool focused)
        {
            var clip=pose.animationClip;
            bool known=images.TryGetValue(clip?clip.GetInstanceID():0,out var frame);
            if((!known || PreviewService.Stale(frame)) && avatar && PreviewService.TryBorrow(avatar.gameObject,lens,clip,out var borrowed))
            {
                images[clip.GetInstanceID()]=frame=borrowed;
                known=true;
            }
            bool waiting=clip && (!known || (!frame.Image && frame.Warning==null));
            bool failed=known && !frame.Image && frame.Warning!=null;
            bool stale=known && frame.Image && PreviewService.Stale(frame);
            string state=!clip?Strings.NoClip:missing.Contains(pose)?Strings.Missing:waiting?Strings.Waiting:
                failed?Strings.Failed:stale?Strings.Stale:frame.Warning!=null?Strings.Warning:null;

            bool on=selected.Contains(pose);
            var title=new GUIContent(Name(pose));
            var texture=frame.Image?frame.Image:!pose.autoThumbnail?LegacyIcon.Display(pose.thumbnail):null;
            var icon=state==null || waiting?null:!clip || failed?Skin.Error:Skin.Warning;
            if(grid)
            {
                float size=IconSize;
                var tile=new Rect(Mathf.Round(rect.center.x-size/2),rect.y+3,size,size);
                if(on) Skin.Selection.Draw(tile,false,false,true,focused);
                Picture(tile,texture);
                if(icon) GUI.DrawTexture(new Rect(tile.xMax-16,tile.y,16,16),icon);
                float width=Skin.Cell.CalcSize(title).x;
                bool fits=width<=rect.width-2;
                if(!fits) width=rect.width-2;
                (fits?Skin.Cell:Skin.Clipped).Draw(new Rect(Mathf.Round(rect.center.x-width/2),tile.yMax+1,width,LabelHeight-2),title,false,false,on,focused);
            }
            else
            {
                if(on) Skin.Selection.Draw(new Rect(0,rect.y,rect.xMax,rect.height),false,false,true,focused);
                Picture(new Rect(rect.x+2,rect.y+2,32,32),texture);
                float right=rect.xMax-4;
                if(state!=null)
                {
                    var text=new GUIContent(state);
                    float width=Skin.Status.CalcSize(text).x;
                    right-=width;
                    using(new EditorGUI.DisabledScope(waiting && !on))
                        Skin.Status.Draw(new Rect(right,rect.y,width,rect.height),text,false,false,false,false);
                    if(icon)
                    {
                        right-=18;
                        GUI.DrawTexture(new Rect(right,rect.y+10,16,16),icon);
                    }
                }
                Skin.Label.Draw(new Rect(rect.x+38,rect.y,Mathf.Max(0,right-rect.x-42),rect.height),title,false,false,on,focused);
            }
            string hint=title.text+(clip && clip.name!=title.text?"\n"+clip.name:"")+(state==null?"":"\n"+(frame.Warning??state));
            GUI.Label(rect,new GUIContent("",hint),GUIStyle.none);
            return (automatic || deferred.Contains(clip)) && avatar && !EditorUtility.IsPersistent(avatar) && clip &&
                (waiting || (automatic && stale));
        }

        static void Picture(Rect rect,Texture texture)
        {
            if(texture) {GUI.DrawTexture(rect,texture,ScaleMode.ScaleToFit);return;}
            var old=GUI.color;
            GUI.color=new Color(old.r,old.g,old.b,old.a*.35f);
            float inset=rect.width*.15f;
            GUI.DrawTexture(new Rect(rect.x+inset,rect.y+inset,rect.width-inset*2,rect.height-inset*2),
                DynamicVariables.Settings.Menu.pose.thumbnail,ScaleMode.ScaleToFit);
            GUI.color=old;
        }

        // Status on the left, size slider on the right. Dragging the bar resizes the area, as with the Inspector preview.
        void Footer(Rect rect)
        {
            var e=Event.current;
            int id=GUIUtility.GetControlID(ResizeHash,FocusType.Passive,rect);
            var slider=new Rect(rect.xMax-74,rect.y+2,66,rect.height-4);
            var bar=new Rect(rect.x,rect.y,rect.width-80,rect.height);
            if(e.type==EventType.DragUpdated && DragAndDrop.objectReferences.Length>0 && !dropping) {dropping=true;Repaint();}
            if(e.type==EventType.DragExited) {dropping=false;Repaint();}
            if((e.type==EventType.DragUpdated || e.type==EventType.DragPerform) && rect.Contains(e.mousePosition)) Receive((PoseCategory)null);
            if(e.type==EventType.Repaint)
            {
                Skin.Header.Draw(rect,false,false,false,false);
                bool over=dropping && rect.Contains(e.mousePosition);
                if(over) Skin.Selection.Draw(rect,false,false,true,true);
                Skin.Status.Draw(new Rect(bar.x+6,bar.y,bar.width-6,bar.height),new GUIContent(dropping?Strings.Drop:Status()),false,false,over,over);
            }
            EditorGUI.BeginChangeCheck();
            float value=GUI.HorizontalSlider(slider,zoom,0,1);
            if(EditorGUI.EndChangeCheck())
            {
                zoom=value<ListZone?0:value;
                EditorPrefs.SetFloat(AplText.Pref+"zoom",zoom);
                if(cursor>=0) reveal=cursor;
            }
            EditorGUIUtility.AddCursorRect(bar,MouseCursor.ResizeVertical);
            switch(e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button==0 && bar.Contains(e.mousePosition):
                    GUIUtility.hotControl=id;
                    height=viewport.height;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl==id:
                    height=Mathf.Clamp(height+e.delta.y,MinHeight,MaxHeight);
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl==id:
                    GUIUtility.hotControl=0;
                    EditorPrefs.SetFloat(AplText.Pref+"height",height);
                    e.Use();
                    break;
            }
        }

        string Status()
        {
            int stale=images.Values.Count(f=>f.Image && PreviewService.Stale(f));
            if(stale>0) return AplText.Get("StaleCount",stale);
            if(selected.Count>1) return Strings.Selected(selected.Count);
            if(query=="") return ShortNotice?notice:AplText.Get("PoseCount",Data.categories.Sum(g=>g.poses.Count),Data.categories.Count);
            int groups=rows.Count(r=>r.pose==null);
            return AplText.Get("PoseCount",rows.Count-groups,groups);
        }

        // Short messages go in the bar, so a finished preview does not push the list down.
        bool ShortNotice => notice!="" && !notice.Contains("\n") &&
            EditorStyles.miniLabel.CalcSize(new GUIContent(notice)).x<EditorGUIUtility.currentViewWidth-130;

        void Fold(PoseCategory group,bool all)
        {
            bool open=collapsed.Contains(group);
            foreach(var item in all?Data.categories:new List<PoseCategory>{group})
                if(open) collapsed.Remove(item);
                else collapsed.Add(item);
            Reindex();
        }

        internal void SelectAll()
        {
            groupOptions=false;
            selected.UnionWith(rows.Where(r=>r.pose!=null).Select(r=>r.pose));
            Remember();
        }

        internal void Deselect()
        {
            groupOptions=false;
            selected.Clear();
            anchor=cursor=-1;
            Remember();
        }

        internal void SelectGroup(PoseCategory group)
        {
            notice="";
            Deselect();
            current=group;
            groupOptions=true;
        }

        static void Add(GenericMenu menu,string text,Action action,bool enabled=true,bool on=false)
        {
            var content=new GUIContent(text);
            if(enabled) menu.AddItem(content,on,()=>action());
            else menu.AddDisabledItem(content,on);
        }

        GenericMenu GroupMenu(PoseCategory group)
        {
            var menu=new GenericMenu();
            int index=Data.categories.IndexOf(group);
            Add(menu,Strings.GenerateGroup,()=>Later(()=>Generate(group.poses)));
            Add(menu,Strings.Sync,()=>Later(()=>Folder(group)));
            menu.AddSeparator("");
            Add(menu,Strings.Up,()=>Later(()=>MoveGroup(group,-1)),index>0);
            Add(menu,Strings.Down,()=>Later(()=>MoveGroup(group,1)),index+1<Data.categories.Count);
            menu.AddSeparator("");
            Add(menu,Strings.DeleteGroup,()=>Later(()=>DeleteGroup(group)));
            return menu;
        }

        GenericMenu PoseMenu(PoseEntry pose)
        {
            var menu=new GenericMenu{allowDuplicateNames=true};
            Add(menu,selected.Count>1?AplText.Get("GenerateSelected",selected.Count):Strings.Generate,()=>Later(()=>Generate(selected)));
            Add(menu,Strings.LocateClip,()=>EditorGUIUtility.PingObject(pose.animationClip),pose.animationClip);
            // A slash would start another submenu.
            foreach(var group in Data.categories)
                Add(menu,AplText.Get("MoveTo")+"/"+(group.name??"").Replace('/','\u2215'),()=>Later(()=>Move(group,null)));
            menu.AddSeparator("");
            Add(menu,Strings.Delete,()=>Later(DeleteSelection));
            return menu;
        }

        internal void MoveGroup(PoseCategory group,int step)
        {
            int index=Data.categories.IndexOf(group), next=index+step;
            if(index<0 || next<0 || next>=Data.categories.Count) return;
            Edit(()=>Data.categories.Reverse(Math.Min(index,next),2));
        }

        void DeleteGroup(PoseCategory group)
        {
            if(!EditorUtility.DisplayDialog(Strings.DeleteGroup,group.name,Strings.Delete,Strings.Cancel)) return;
            groupOptions=false;
            Edit(()=>Data.categories.Remove(group));
        }
    }
}
