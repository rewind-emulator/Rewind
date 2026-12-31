using Android.App;
using Android.Runtime;

namespace Rewind.Mobile;

[Application]
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	public override void OnCreate()
	{
		base.OnCreate();
		// Android starts an app in "/", which it may not look into. A core that reads a relative path there
		// (Xenia: config/<title>.config.toml) takes the whole app down with it.
		Directory.CreateDirectory(Rewind.Core.Services.SaveStore.SystemFolder);
		Directory.SetCurrentDirectory(Rewind.Core.Services.SaveStore.SystemFolder);
	}
}
