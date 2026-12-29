using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Security.Cryptography; using System.Threading; using System.Windows; using System.Windows.Automation.Peers; using System.Windows.Automation.Provider; using System.Windows.Controls; using System.Windows.Media;
static class E2E {
 static string Base=AppDomain.CurrentDomain.BaseDirectory;
 [STAThread] static int Main(string[] a){
  AppDomain.CurrentDomain.AssemblyResolve+=(o,e)=>{var p=Path.Combine(Base,"_Lib",new AssemblyName(e.Name).Name+".dll");return File.Exists(p)?Assembly.LoadFrom(p):null;};
  Environment.CurrentDirectory=Base;
  if(a[0]=="make"){Make.Run(a[1]);return 0;}
  return Run.Go(a);
 }
}
static class Make {
 [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool CreateHardLinkW(string n,string e,IntPtr z);
 static void Fill(string p,byte b){var buf=new byte[1<<20];for(int i=0;i<buf.Length;i++)buf[i]=(byte)(b+i*7);using(var f=File.Create(p))for(int i=0;i<400;i++)f.Write(buf,0,buf.Length);}
 public static void Pak(string root,string outPak,string name,string uuid,int ver,string filler){
  var src=Path.Combine(root,"src_"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(src+"\\Mods\\"+name);Directory.CreateDirectory(src+"\\Public\\"+name);
  File.WriteAllText(src+"\\Mods\\"+name+"\\meta.lsx",$@"<?xml version=""1.0"" encoding=""utf-8""?><save><version major=""3"" minor=""6"" revision=""4"" build=""0""/><region id=""Config""><node id=""root""><children><node id=""Dependencies""/><node id=""ModuleInfo""><attribute id=""Author"" value=""Tester"" type=""22""/><attribute id=""Description"" value=""Test"" type=""22""/><attribute id=""Folder"" value=""{name}"" type=""30""/><attribute id=""MD5"" value="""" type=""23""/><attribute id=""Name"" value=""{name}"" type=""22""/><attribute id=""Tags"" value="""" type=""30""/><attribute id=""Type"" value=""Add-on"" type=""22""/><attribute id=""UUID"" value=""{uuid}"" type=""22""/><attribute id=""Version"" value=""{ver}"" type=""4""/></node></children></node></region></save>");
  File.WriteAllText(src+"\\Public\\"+name+"\\info.txt",name+ver);
  if(filler!=null)foreach(var x in"abc")CreateHardLinkW(src+"\\Public\\"+name+"\\"+x+".bin",filler,IntPtr.Zero);
  Directory.CreateDirectory(Path.GetDirectoryName(outPak));
  new LSLib.LS.Packager().CreatePackage(outPak,src,new LSLib.LS.PackageCreationOptions{Version=LSLib.LS.Enums.PackageVersion.V13});
 }
 public static void Run(string root){
  string mods=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Larian Studios\\Divinity Original Sin 2 Definitive Edition");
  Directory.CreateDirectory(mods+"\\Mods");Directory.CreateDirectory(mods+"\\PlayerProfiles\\Public");Directory.CreateDirectory(root);
  File.WriteAllText(mods+"\\PlayerProfiles\\Public\\modsettings.lsx",@"<?xml version=""1.0"" encoding=""utf-8""?><save><version major=""3"" minor=""6"" revision=""4"" build=""0""/><region id=""ModuleSettings""><node id=""root""><children><node id=""ModOrder""><children><node id=""Module""><attribute id=""UUID"" value=""11111111-1111-1111-1111-111111111111"" type=""22""/></node></children></node><node id=""Mods""><children><node id=""ModuleShortDesc""><attribute id=""Folder"" value=""BigMod"" type=""30""/><attribute id=""MD5"" value="""" type=""23""/><attribute id=""Name"" value=""BigMod"" type=""22""/><attribute id=""UUID"" value=""11111111-1111-1111-1111-111111111111"" type=""22""/><attribute id=""Version"" value=""268435456"" type=""4""/></node></children></node></children></node></region></save>");
  string f1=root+"\\f1.bin",f2=root+"\\f2.bin";Fill(f1,1);Fill(f2,99);
  int v1=1<<28,v2=(1<<28)|(1<<24);
  Pak(root,mods+"\\Mods\\BigMod.pak","BigMod","11111111-1111-1111-1111-111111111111",v1,f1);
  Pak(root,mods+"\\Mods\\SmallMod.pak","SmallMod","22222222-2222-2222-2222-222222222222",v1,null);
  Thread.Sleep(1500);
  Pak(root,root+"\\staging\\BigMod.pak","BigMod","11111111-1111-1111-1111-111111111111",v2,f2);
  Pak(root,root+"\\workshop\\1666118469\\RemovedMod.pak","RemovedMod","33333333-3333-3333-3333-333333333333",v1,null);
  Directory.CreateDirectory(root+"\\workshop\\1499447796");foreach(var p in Directory.GetFiles(mods+"\\Mods","BigMod*.pak"))File.Copy(p,root+"\\workshop\\1499447796\\"+Path.GetFileName(p));
  // Local copies are newer than the Workshop ones, as after a normal install
  foreach(var p in Directory.GetFiles(mods+"\\Mods","*.pak"))File.SetLastWriteTimeUtc(p,DateTime.UtcNow);
  var baseDir=AppDomain.CurrentDomain.BaseDirectory;Directory.CreateDirectory(baseDir+"Data");Directory.CreateDirectory(baseDir+"Orders");
  File.WriteAllText(baseDir+"Data\\settings.json","{\"WorkshopPath\":\""+(root+"\\workshop").Replace("\\","/")+"\",\"LoadOrderPath\":\"Orders\",\"CheckForUpdates\":false,\"LogEnabled\":true,\"DisableMissingModWarnings\":true}");
  File.WriteAllText(baseDir+"Orders\\MyOrder.json","{\"Order\":[{\"UUID\":\"11111111-1111-1111-1111-111111111111\",\"Name\":\"BigMod\"}]}");
  foreach(var p in Directory.GetFiles(mods+"\\Mods").Concat(Directory.GetFiles(root+"\\staging")))Console.WriteLine(p+" "+new FileInfo(p).Length);
 }
}
static class Run {
 static Application app; static dynamic D; static DivinityModManager.ViewModels.MainWindowViewModel vm; static DivinityModManager.Views.MainWindow win; static int fails;
 static T Ui<T>(Func<T> f)=>app.Dispatcher.Invoke(f);
 static void Check(string n,bool ok,string extra=""){Console.WriteLine($"{(ok?"PASS":"FAIL")} {n} {extra}");if(!ok)fails++;}
 static string Hash(string p){using(var s=SHA256.Create())using(var f=File.OpenRead(p))return BitConverter.ToString(s.ComputeHash(f)).Replace("-","").Substring(0,16);}
 static IEnumerable<DependencyObject> Walk(DependencyObject o){yield return o;for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)foreach(var c in Walk(VisualTreeHelper.GetChild(o,i)))yield return c;}
 static string Alert()=>Ui(()=>string.Join("|",Walk((DependencyObject)win.FindName("AlertBar")).OfType<TextBlock>().Where(t=>t.IsVisible&&!string.IsNullOrEmpty(t.Text)).Select(t=>t.Text)));
 static bool Busy()=>Ui(()=>vm.IsRefreshing||vm.IsRefreshingWorkshop||vm.IsUpdatingWorkshopMods||vm.MainProgressIsActive);
 static bool Idle(int sec){var sw=Stopwatch.StartNew();int q=0;while(sw.Elapsed.TotalSeconds<sec){q=Busy()?0:q+1;if(q>=8)return true;Thread.Sleep(250);}return false;}
 static void Shot(string n){try{var b=System.Windows.Forms.Screen.PrimaryScreen.Bounds;using(var bmp=new System.Drawing.Bitmap(b.Width,b.Height)){using(var g=System.Drawing.Graphics.FromImage(bmp))g.CopyFromScreen(0,0,0,0,b.Size);var ms=new MemoryStream();bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Png);Console.WriteLine($"SHOT {n} {Convert.ToBase64String(ms.ToArray())}");}}catch(Exception e){Console.WriteLine("shot failed "+e.Message);}}
 static bool Click(string name){return Ui(()=>{var b=(Button)win.FindName(name);if(!b.IsEnabled)return false;((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();return true;});}
 static string Mods(){return Ui(()=>"active="+string.Join(",",vm.ActiveMods.Select(m=>m.Name+" "+m.Version.Version))+" inactive="+string.Join(",",vm.InactiveMods.Select(m=>m.Name+" "+m.Version.Version))+" order="+vm.SelectedModOrder?.Name);}
 public static int Go(string[] a){
  typeof(Application).GetField("_resourceAssembly",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,typeof(DivinityModManager.App).Assembly);
  var ap=new DivinityModManager.App();ap.InitializeComponent();app=ap;
  new Thread(()=>{try{Drive(a);}catch(Exception e){Console.WriteLine("FAIL driver "+e);fails++;Shot("error");}Console.WriteLine("RESULT fails="+fails);Environment.Exit(fails);}){IsBackground=true}.Start();
  app.Run();return 9;
 }
 static void Drive(string[] a){
  string root=a[1],mods=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Larian Studios\\Divinity Original Sin 2 Definitive Edition\\Mods\\");
  var sw=Stopwatch.StartNew();while(sw.Elapsed.TotalSeconds<60){Thread.Sleep(500);try{win=DivinityModManager.Views.MainWindow.Self;if(win!=null&&(vm=Ui(()=>win.ViewModel))!=null&&Ui(()=>vm.Mods.Count)>0)break;}catch(Exception){}}
  Check("app loads",Idle(60),Mods());Ui(()=>{win.WindowState=WindowState.Normal;win.Left=0;win.Top=0;win.Width=1000;win.Height=600;win.Topmost=true;return 0;});Thread.Sleep(500);
  if(a[0]=="nosteam"){Check("click",Click("UpdateWorkshopModsButton"));Check("finishes",Idle(60));Console.WriteLine("ALERT "+Alert());Shot("nosteam");Check("explains Steam isn't running",Alert().Contains("Could not connect to Steam"));return;}
  string b0=Hash(mods+"BigMod.pak"),b1=Hash(mods+"BigMod_1.pak"),n0=Hash(root+"\\staging\\BigMod.pak"),n1=Hash(root+"\\staging\\BigMod_1.pak");
  Check("split mod has different parts",b0!=n0&&b1!=n1);
  // game running
  Ui(()=>{vm.SelectedModOrderIndex=vm.ModOrderList.ToList().FindIndex(o=>o.Name=="MyOrder");return 0;});Thread.Sleep(1000);
  File.Copy(Environment.SystemDirectory+"\\ping.exe",root+"\\EoCApp.exe",true);var g=Process.Start(new ProcessStartInfo(root+"\\EoCApp.exe","-n 60 127.0.0.1"){UseShellExecute=false,CreateNoWindow=true});
  Thread.Sleep(500);Click("UpdateWorkshopModsButton");Thread.Sleep(1500);Check("refuses while game runs",Alert().Contains("Close the game")&&!Busy(),Alert());g.Kill();g.WaitForExit();
  // unsaved change to a saved order
  Ui(()=>{var m=vm.InactiveMods.First(x=>x.Name=="SmallMod");vm.InactiveMods.Remove(m);m.IsActive=true;m.Index=1;vm.ActiveMods.Add(m);vm.SelectedModOrder.Add(m);return 0;});
  Console.WriteLine("BEFORE "+Mods());Shot("before");
  // cancel
  Environment.SetEnvironmentVariable("MOCK_POLLS","400");Check("click (cancel)",Click("UpdateWorkshopModsButton"));Thread.Sleep(6000);
  Console.WriteLine("PROGRESS "+Ui(()=>vm.MainProgressTitle+" / "+vm.MainProgressWorkText+" / "+vm.MainProgressValue));Shot("downloading");
  Check("locked while updating",Ui(()=>!((Button)win.FindName("UpdateWorkshopModsButton")).IsEnabled&&vm.IsLocked));
  Ui(()=>{vm.CancelMainProgressCommand.Execute(null);return 0;});Check("cancel finishes",Idle(30),Alert());
  Check("cancel changes nothing",Hash(mods+"BigMod.pak")==b0&&Hash(mods+"BigMod_1.pak")==b1&&Process.GetProcessesByName("SteamWorkshopUpdater").Length==0);
  // the real thing
  Environment.SetEnvironmentVariable("MOCK_POLLS","8");Check("click",Click("UpdateWorkshopModsButton"));Thread.Sleep(500);
  Check("update finishes",Idle(180));Console.WriteLine("AFTER "+Mods());Console.WriteLine("ALERT "+Alert());Shot("after");
  Check("both parts copied",Hash(mods+"BigMod.pak")==n0&&Hash(mods+"BigMod_1.pak")==n1);
  Check("list shows new version, unsaved order kept",Mods().StartsWith("active=BigMod 1.1.0.0,SmallMod 1.0.0.0 ")&&Mods().EndsWith("order=MyOrder"));
  Check("message",Alert().Contains("Updated BigMod (1.0.0.0 → 1.1.0.0)"));
  Check("mod not in Mods folder left alone",!File.Exists(mods+"RemovedMod.pak")&&Ui(()=>vm.ModUpdatesViewData.NewMods.Count==1&&vm.ModUpdatesViewData.Updates.Count==0));
  Check("no temp files",Directory.GetFiles(mods).All(p=>p.EndsWith(".pak")),string.Join(",",Directory.GetFiles(mods).Select(Path.GetFileName)));
  // nothing new
  Check("click again",Click("UpdateWorkshopModsButton"));Thread.Sleep(500);Check("second run finishes",Idle(60));Check("up to date",Alert().Contains("up to date"),Alert());
  // copy from updates view
  Ui(()=>{vm.ModUpdatesViewVisible=true;return 0;});Thread.Sleep(1000);Shot("updatesview");
  Ui(()=>{vm.ModUpdatesViewData.SelectAll(true);vm.ModUpdatesViewData.CopySelectedMods();return 0;});Thread.Sleep(500);
  Check("updates view copy refreshes by itself",Idle(60)&&Ui(()=>vm.InactiveMods.Any(m=>m.Name=="RemovedMod"))&&File.Exists(mods+"RemovedMod.pak"),Mods());Check("copy message",Alert().Contains("Copied 1 mod"),Alert());Shot("copied");
  Check("order still kept",Ui(()=>vm.ActiveMods.Count==2));
 }
}
