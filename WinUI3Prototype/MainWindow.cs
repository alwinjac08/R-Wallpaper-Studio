using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Text;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace WallpaperStudio;

// Native WinUI interface. Wallpaper application/service integration remains separate.
public sealed partial class MainWindow : Window
{
    private const double DesignWidth=1014, DesignHeight=1110;
    private const string Paper="#F6F6FF", Card="#EBEBF9", Navy="#0E2058", Active="#082FA6", Inactive="#A6083F";
    private readonly Canvas artboard=new() { Width=DesignWidth,Height=DesignHeight,Background=Brush(Paper) };
    private readonly Canvas wallpaperContent=new() { Width=DesignWidth,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top };
    private readonly ScrollViewer wallpaperScroll=new() {
        Width=DesignWidth,Height=865,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        HorizontalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        VerticalScrollMode=ScrollMode.Enabled,HorizontalContentAlignment=HorizontalAlignment.Left,
        VerticalContentAlignment=VerticalAlignment.Top,ZoomMode=ZoomMode.Disabled
    };
    private readonly FontFamily inter=new("ms-appx:///Assets/Inter.ttf#Inter");
    private readonly StudioState document=new();
    private readonly Dictionary<string,ImageSource> imageCache=new();
    private sealed class InlineCarouselView
    {
        public WallpaperRole Role { get; init; }
        public Canvas Card { get; init; } = null!;
        public Border Surface { get; init; } = null!;
        public TextBlock Title { get; init; } = null!;
        public Canvas SinglePanel { get; init; } = null!;
        public Canvas CarouselPanel { get; init; } = null!;
        public TextBlock StackName { get; init; } = null!;
        public TextBlock StackStatus { get; init; } = null!;
        public TextBlock StackSize { get; init; } = null!;
        public TextBlock StackDate { get; init; } = null!;
        public Canvas Rows { get; init; } = null!;
        public ScrollViewer Scroll { get; init; } = null!;
        public Button AddImage { get; init; } = null!;
        public Button SelectFolder { get; init; } = null!;
        public Button RemoveImage { get; init; } = null!;
        public Button SetActive { get; init; } = null!;
        public Button CropImage { get; init; } = null!;
        public ToggleButton Checkbox { get; init; } = null!;
        public ToggleButton AudioCheckbox { get; init; } = null!;
        public RectangleGeometry Clip { get; init; } = null!;
        public TranslateTransform SingleSlide { get; init; } = null!;
        public TranslateTransform CarouselSlide { get; init; } = null!;
        public double CurrentHeight { get; set; }
        public double TargetHeight { get; set; }
        public double CurrentMix { get; set; }
        public double TargetMix { get; set; }
        public Dictionary<string,(Canvas Row,CarouselGrip Grip)> RowViews { get; } = new();
        public Dictionary<string,Border> RowSurfaces { get; } = new();
        public string? LastPreviewId { get; set; }
    }
    private readonly Dictionary<WallpaperRole,CardView> cards=new();
    private readonly Dictionary<WallpaperRole,InlineCarouselView> carousels=new();
    private ToggleButton matchCheckbox=null!, matchHomeCheckbox=null!;
    private TranslateTransform? rotationSlide, lockSlide, locSlide, mapSlide;
    private Image? rotationArrow;
    private bool layoutAnimating;
    private long lastRenderTick;
    private double lockTopCurrent=268, locTopCurrent=570, mapTopCurrent=857, contentHeightCurrent=1128, rotationMixCurrent;
    private double lockTopTarget=268, locTopTarget=570, mapTopTarget=857, contentHeightTarget=1128, rotationMixTarget;
    private bool pickerOpen,closed;
    private readonly bool verification=Environment.GetCommandLineArgs().Contains("--verify");
    private readonly bool capture=Environment.GetCommandLineArgs().Contains("--capture");
    private readonly bool releaseVerification=Environment.GetCommandLineArgs().Contains("--verify-first-run");

    public MainWindow()
    {
        Title="R - Wallpaper Studio V4";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,"app_icon.ico"));
        var host=new Grid { Background=Brush(Paper),RequestedTheme=ElementTheme.Light,
            KeyboardAcceleratorPlacementMode=KeyboardAcceleratorPlacementMode.Hidden };
        host.Children.Add(new Viewbox { Child=artboard,Stretch=Stretch.Uniform });
        Content=host;
        var presenter=(OverlappedPresenter)AppWindow.Presenter;
        presenter.SetBorderAndTitleBar(false,false); presenter.IsResizable=false;
        var area=DisplayArea.GetFromWindowId(AppWindow.Id,DisplayAreaFallback.Primary).WorkArea;
        double fit=Math.Min(1,Math.Min((area.Width-80)/DesignWidth,(area.Height-60)/DesignHeight));
        int width=(int)Math.Round(DesignWidth*fit),height=(int)Math.Round(DesignHeight*fit);
        AppWindow.MoveAndResize(new RectInt32(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2,width,height));
        Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(
            Microsoft.UI.Input.NonClientRegionKind.Caption,[new RectInt32(0,0,(int)(870*fit),(int)(48*fit))]);
        document.CarouselEnabled=Environment.GetCommandLineArgs().Any(a=>a is "--carousel" or "--selected");
        if(Environment.GetCommandLineArgs().Contains("--selected")) document.SelectImage("home");
        BuildChrome();
        BuildWallpaperCard(WallpaperRole.Default,0,252,"Default Wallpaper");
        BuildWallpaperCard(WallpaperRole.LockScreen,268,286,"Default Lock screen Wallpaper");
        BuildWallpaperCard(WallpaperRole.Location,570,271,"Location Based Wallpaper");
        BuildLocations(); RefreshCards(); RefreshCarousel(); RefreshLayout(false);
        for(int i=0;i<3;i++)
        {
            int preview=i;
            var shortcut=new KeyboardAccelerator { Key=(Windows.System.VirtualKey)((int)Windows.System.VirtualKey.Number1+i),Modifiers=Windows.System.VirtualKeyModifiers.Control };
            shortcut.Invoked+=(_,e)=> { document.CarouselEnabled=preview!=0; if(preview==2) document.SelectImage("home"); RefreshCarousel(); RefreshLayout(); e.Handled=true; };
            host.KeyboardAccelerators.Add(shortcut);
        }
        Activated+=(_,e)=> {
            windowActive=e.WindowActivationState!=WindowActivationState.Deactivated;
            if(windowActive && mapReady && !verification && !capture) _=RequestCurrentLocationAsync(false);
            if(!windowActive && !pickerOpen && !verification && !capture && (document.SelectedDefaultImageId!=null || document.SelectedImageId!=null))
            {
                document.ClearSelection(WallpaperRole.Default);
                document.ClearSelection(WallpaperRole.Location);
                RefreshSelectionVisuals();
            }
        };
        Closed+=(_,_)=> { closed=true;layoutAnimating=false;CompositionTarget.Rendering-=OnLayoutRender;FinishCarouselDrag(true); DisposeMap(); };
        if(verification || capture) artboard.Loaded+=async (_,_)=>await VerifyAndCaptureAsync();
        else artboard.Loaded+=async (_,_)=> { await LoadBackendAsync();if(releaseVerification)await VerifyFirstRunAsync(); };
    }
    private static SolidColorBrush Brush(string hex)=>new(ColorHelper.FromArgb(255,Convert.ToByte(hex.Substring(1,2),16),Convert.ToByte(hex.Substring(3,2),16),Convert.ToByte(hex.Substring(5,2),16)));
    private static T Place<T>(Canvas parent,T element,double x,double y) where T:UIElement
    { Canvas.SetLeft(element,x); Canvas.SetTop(element,y); parent.Children.Add(element); return element; }
    private TextBlock Text(Canvas parent,string value,double x,double y,double size=14,string color="#000000",bool semibold=false,double width=double.NaN,double height=double.NaN)=>
        Place(parent,new TextBlock { Text=value,FontFamily=inter,FontSize=size,FontWeight=semibold?FontWeights.SemiBold:FontWeights.Light,
            Foreground=Brush(color),Width=width,Height=height,TextWrapping=TextWrapping.NoWrap,LineHeight=size*1.35,LineStackingStrategy=LineStackingStrategy.BlockLineHeight },x,y);
    private static Border Surface(Canvas parent,double x,double y,double width,double height,string color,double radius=14)=>
        Place(parent,new Border { Width=width,Height=height,Background=Brush(color),CornerRadius=new CornerRadius(radius) },x,y);
    private ImageSource ImageFor(WallpaperImage image)
    {
        if(!imageCache.TryGetValue(image.Id,out var source)) imageCache[image.Id]=source=new BitmapImage(new Uri(image.Source)) { DecodePixelWidth=640 };
        return source;
    }
    private Border Photo(Canvas parent,WallpaperImage image,double x,double y,double width=283,double height=178)
    {
        var box=Surface(parent,x,y,width,height,Paper);
        box.Clip=new RectangleGeometry { Rect=new Rect(0,0,width,height) };
        var layers=new Grid { Width=width,Height=height };
        var back=new Border { Width=width,Height=height,CornerRadius=new CornerRadius(14),Opacity=0,RenderTransformOrigin=new Point(0.5,0.5),RenderTransform=new ScaleTransform() };
        var fg=new TransformGroup(); fg.Children.Add(new ScaleTransform()); fg.Children.Add(new TranslateTransform());
        var front=new Border { Width=width,Height=height,CornerRadius=new CornerRadius(14),Opacity=1,RenderTransformOrigin=new Point(0.5,0.5),RenderTransform=fg };
        layers.Children.Add(back); layers.Children.Add(front);
        box.Child=layers;
        SetPhoto(box,image,false);
        return box;
    }
    private void SetPhoto(Border box,WallpaperImage image,bool animate=false)
    {
        var source=ImageFor(image);
        if(box.Child is not Grid layers || layers.Children.Count<2 || layers.Children[0] is not Border back || layers.Children[1] is not Border front)
        {
            box.Background=new ImageBrush { ImageSource=source,Stretch=Stretch.UniformToFill };
            return;
        }
        var oldBrush=front.Background as ImageBrush;
        if(!animate || oldBrush?.ImageSource==null || ReferenceEquals(oldBrush.ImageSource,source))
        {
            back.Opacity=0;
            front.Background=new ImageBrush { ImageSource=source,Stretch=Stretch.UniformToFill };
            front.Opacity=1;
            if(front.RenderTransform is TransformGroup fg && fg.Children[0] is ScaleTransform fs && fg.Children[1] is TranslateTransform ft)
            { fs.ScaleX=1; fs.ScaleY=1; ft.Y=0; }
            return;
        }
        back.Background=oldBrush;
        back.Opacity=1;
        var backScale=back.RenderTransform as ScaleTransform ?? new ScaleTransform();
        back.RenderTransform=backScale;
        backScale.ScaleX=1.0; backScale.ScaleY=1.0;

        front.Background=new ImageBrush { ImageSource=source,Stretch=Stretch.UniformToFill };
        front.Opacity=0;
        var frontGroup=(TransformGroup)front.RenderTransform;
        var frontScale=(ScaleTransform)frontGroup.Children[0];
        var frontSlide=(TranslateTransform)frontGroup.Children[1];
        frontScale.ScaleX=1.0; frontScale.ScaleY=1.0; frontSlide.Y=0;

        var sb=new Storyboard();
        var ease=new CubicEase { EasingMode=EasingMode.EaseInOut };
        var dur=TimeSpan.FromMilliseconds(320);
        void Add(DependencyObject target,string prop,double to) { var a=new DoubleAnimation { To=to,Duration=dur,EasingFunction=ease }; Storyboard.SetTarget(a,target); Storyboard.SetTargetProperty(a,prop); sb.Children.Add(a); }
        Add(back,"Opacity",0.0);
        Add(front,"Opacity",1.0);
        sb.Begin();
    }
    private static Image IconAsset(Canvas parent,string asset,double x,double y,double width,double height)=>
        Place(parent,new Image { Width=width,Height=height,Source=new BitmapImage(new Uri("ms-appx:///Assets/"+asset)),Stretch=Stretch.Fill },x,y);
    private static void AttachPressAnimation(FrameworkElement element,double pressedScale=0.94)
    {
        element.RenderTransformOrigin=new Point(0.5,0.5);
        ScaleTransform scale;
        if(element.RenderTransform is TransformGroup group)
        {
            scale=group.Children.OfType<ScaleTransform>().FirstOrDefault() ?? new ScaleTransform();
            if(!group.Children.Contains(scale)) group.Children.Insert(0,scale);
        }
        else if(element.RenderTransform is ScaleTransform existing) scale=existing;
        else if(element.RenderTransform is Transform other)
        {
            scale=new ScaleTransform();
            var tg=new TransformGroup(); tg.Children.Add(scale); tg.Children.Add(other);
            element.RenderTransform=tg;
        }
        else { scale=new ScaleTransform(); element.RenderTransform=scale; }

        void AnimateTo(double target,int ms,EasingFunctionBase ease)
        {
            var sb=new Storyboard();
            foreach(string prop in new[]{"ScaleX","ScaleY"})
            {
                var anim=new DoubleAnimation { To=target,Duration=TimeSpan.FromMilliseconds(ms),EasingFunction=ease,EnableDependentAnimation=false };
                Storyboard.SetTarget(anim,scale);
                Storyboard.SetTargetProperty(anim,prop);
                sb.Children.Add(anim);
            }
            sb.Begin();
        }
        element.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>AnimateTo(pressedScale,75,new CubicEase { EasingMode=EasingMode.EaseOut })),true);
        void Release(object _,PointerRoutedEventArgs __)=>AnimateTo(1.0,220,new BackEase { EasingMode=EasingMode.EaseOut,Amplitude=0.35 });
        element.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler(Release),true);
        element.PointerExited+=Release;
        element.PointerCanceled+=Release;
        element.PointerCaptureLost+=Release;
    }
    private static ControlTemplate ButtonTemplate(string type="Button")=>(ControlTemplate)XamlReader.Load(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='"+type+"'>"+
        "<Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='{TemplateBinding CornerRadius}'>"+
        "<ContentPresenter Content='{TemplateBinding Content}' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></ControlTemplate>");
    private Button ActionButton(Canvas parent,string label,double x,double y,Action? click=null,string fill=Navy,string foreground=Paper,double width=143,double height=55,double fontSize=18,bool semibold=true)
    {
        var button=new Button { Width=width,Height=height,Padding=new Thickness(0),BorderThickness=new Thickness(0),
            Background=Brush(fill),CornerRadius=new CornerRadius(14),Template=ButtonTemplate(),UseSystemFocusVisuals=true,
            Content=new TextBlock { Text=label,FontFamily=inter,FontSize=fontSize,FontWeight=semibold?FontWeights.SemiBold:FontWeights.Light,Foreground=Brush(foreground) } };
        AutomationProperties.SetName(button,label);
        button.IsEnabledChanged+=(_,_)=>button.Opacity=button.IsEnabled?1:0.45;
        if(click!=null) button.Click+=(_,_)=>click();
        AttachPressAnimation(button,width<40?0.88:0.94);
        return Place(parent,button,x,y);
    }
    private ToggleButton Check(Canvas parent,string label,double x,double y,bool isChecked,Action<bool> changed)
    {
        var box=new ToggleButton { Width=18,Height=18,MinWidth=0,MinHeight=0,Padding=new Thickness(0),
            CornerRadius=new CornerRadius(1),Template=ButtonTemplate("ToggleButton"),IsChecked=isChecked,UseSystemFocusVisuals=true };
        AutomationProperties.SetName(box,label); SetCheckVisual(box,isChecked);
        box.Click+=(_,_)=> { SetCheckVisual(box,box.IsChecked==true); changed(box.IsChecked==true); };
        AttachPressAnimation(box,0.84);
        return Place(parent,box,x,y);
    }
    private static void SetCheckVisual(ToggleButton box,bool enabled)
    {
        box.IsChecked=enabled; box.Background=Brush(enabled?Navy:Card);
        box.BorderBrush=Brush(enabled?Navy:"#49454F"); box.BorderThickness=new Thickness(enabled?0:2);
        box.Content=enabled?new FontIcon { Glyph="\uE73E",FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=13,Foreground=Brush("#FFFFFF") }:null;
    }
    private void BuildChrome()
    {
        IconAsset(artboard,"Wallpaper.png",17,12,24,24); Text(artboard,"R - Wallpaper Studio V4",63,16);
        Caption("\uE921",870,()=>((OverlappedPresenter)AppWindow.Presenter).Minimize()); Caption("\uE922",918,null); Caption("\uE8BB",966,Close);
        Text(artboard,"R - Wallpaper Studio",17,65,24,semibold:true);
        Text(artboard,"Configure multi-wallpaper carousel, single wallpaper selection and location privacy.",17,98);
        rotationButton=ActionButton(artboard,"",811,93,ShowRotationOptions,Paper,"#000000",186,29,14,false);
        rotationSlide=new TranslateTransform();
        if(rotationButton.RenderTransform is TransformGroup rtg) rtg.Children.Add(rotationSlide);
        AutomationProperties.SetName(rotationButton,"Rotation time");
        var rotationContent=new Canvas { Width=186,Height=29,IsHitTestVisible=false };
        rotationLabel=Text(rotationContent,"Rotation time: 15 min",10,4);
        rotationArrow=IconAsset(rotationContent,"Arrow.png",156,2,24,24);
        rotationArrow.RenderTransformOrigin=new Point(0.5,0.5);
        rotationArrow.RenderTransform=new RotateTransform();
        rotationButton.Content=rotationContent;
        artboard.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,args)=>
        {
            if(document.SelectedDefaultImageId==null && document.SelectedImageId==null)return;
            if(IsInsideAnyCarouselInteraction(args.OriginalSource as DependencyObject))return;
            document.ClearSelection(WallpaperRole.Default);
            document.ClearSelection(WallpaperRole.Location);
            RefreshSelectionVisuals();
        }),true);
        wallpaperScroll.Content=wallpaperContent; AutomationProperties.SetName(wallpaperScroll,"Wallpaper settings"); Place(artboard,wallpaperScroll,0,146);
        applyButton=ActionButton(artboard,"Apply",688,1030,()=>_=ApplyBackendAsync()); applyButton.IsEnabled=false;
        applicationStatus=Text(artboard,"Loading wallpaper settings…",17,1050,12,"#49454F",width:650);
        ActionButton(artboard,"Close",852,1030,Close,"#CDCDDA","#000000");
    }
    private void Caption(string glyph,double x,Action? click)
    {
        var button=ActionButton(artboard,"",x,0,click,Paper,"#000000",48,48);
        button.Content=new FontIcon { FontFamily=new FontFamily("Segoe Fluent Icons"),Glyph=glyph,FontSize=10,Foreground=Brush("#000000") };
    }
    private sealed record CardView(Canvas Card,Border Surface,Border Preview,TextBlock Path,TextBlock Name,TextBlock Size,TextBlock Date,Button Browse,Button Crop,TextBlock Status);
    private void BuildWallpaperCard(WallpaperRole role,double top,double height,string title)
    {
        bool def=role==WallpaperRole.Default,location=role==WallpaperRole.Location,lockScreen=role==WallpaperRole.LockScreen;
        var card=new Canvas { Width=980,Height=def||location?353:height };
        var clip=new RectangleGeometry { Rect=new Rect(0,0,980,height) };
        card.Clip=clip;
        var bg=Surface(card,0,0,980,height,Card);
        if(lockScreen) { lockSlide=new TranslateTransform { Y=top }; card.RenderTransform=lockSlide; }
        else if(location) { locSlide=new TranslateTransform { Y=top }; card.RenderTransform=locSlide; }
        var photo=Photo(card,document.ForRole(role),17,17); var titleBlock=Text(card,title,325,17,18,semibold:true);
        Text(card,location?"Currently active location-based wallpaper.":"Active when your device is outside saved or marked locations, during startup, shutdown, restart,\nlocking, and all other situations.",325,44,width:638,height:42);

        var singleSlide=new TranslateTransform();
        var singlePanel=new Canvas { Width=980,Height=height,RenderTransform=singleSlide };
        Place(card,singlePanel,0,0);
        if(lockScreen)
        {
            Text(singlePanel,"Match Home Screen:",325,101);
            matchHomeCheckbox=Check(singlePanel,"Match Home Screen",474,102,document.MatchHomeScreen,v=> { document.MatchHomeScreen=v; RefreshCards(); });
            Text(singlePanel,"Match Default Wallpaper",532,101);
            matchCheckbox=Check(singlePanel,"Match Default Wallpaper",704,102,document.MatchDefault,v=> { document.MatchDefault=v; RefreshCards(); });
        }
        var input=Surface(singlePanel,325,140,390,55,Paper);
        var path=new TextBlock { FontFamily=inter,FontSize=14,FontWeight=FontWeights.Light,Foreground=Brush("#000000"),Margin=new Thickness(18,0,0,0),VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap };
        input.Child=path;
        var crop=ActionButton(singlePanel,"Crop",725,140,()=>_=CropImageAsync(role,document.ForRole(role),false),"#DFDFF1",Navy,85,55,16,true); AutomationProperties.SetName(crop,"Crop "+title);
        var browse=ActionButton(singlePanel,"Browse",820,140,()=>_=BrowseAsync(role)); AutomationProperties.SetName(browse,"Browse "+title);
        var name=Text(singlePanel,"",17,216,width:260,height:60);
        double y=location||lockScreen?226:216,sx=location?306:297;
        Text(singlePanel,"Status:",sx,y); var status=Text(singlePanel,location?"Active":"Not Active",sx+50,y,14,location?Active:Inactive);
        var size=Text(singlePanel,"",location?548:558,y); var date=Text(singlePanel,"",784,y);

        if(def || location)
        {
            Text(card,"Audio Enabled:",646,17);
            bool initialAudio=def?document.DefaultAudioAllowed:document.LocationAudioAllowed;
            var audioCb=Check(card,(def?"Default ":"")+"Audio Enabled",758,18,initialAudio,v=> {
                if(def) document.DefaultAudioAllowed=v; else document.LocationAudioAllowed=v;
            });
            Text(card,"Wallpaper Carousel:",804,17);
            bool initialChecked=def?document.DefaultCarouselEnabled:document.CarouselEnabled;
            var cb=Check(card,(def?"Default ":"")+"Wallpaper Carousel",945,18,initialChecked,v=> {
                if(def) document.DefaultCarouselEnabled=v; else document.CarouselEnabled=v;
                document.ClearSelection(role);
                RefreshLayout(); RefreshCarousel(); RefreshCards();
            });
            var carouselSlide=new TranslateTransform { Y=initialChecked?0:14 };
            var carouselPanel=new Canvas { Width=980,Height=353,Visibility=Visibility.Collapsed,RenderTransform=carouselSlide };
            Place(card,carouselPanel,0,0);
            var stackName=Text(carouselPanel,"",17,210,width:283); stackName.TextTrimming=TextTrimming.CharacterEllipsis;
            Text(carouselPanel,"Status:",17,238);
            var stackStatus=Text(carouselPanel,"Not Active",67,238,14,Inactive);
            var stackSize=Text(carouselPanel,"",17,266,width:283);
            var stackDate=Text(carouselPanel,"",17,294,width:283);

            Surface(carouselPanel,325,95,638,241,Paper);
            var rows=new Canvas { Width=638,VerticalAlignment=VerticalAlignment.Top };
            var scroll=new ScrollViewer {
                Width=638,Height=194,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                HorizontalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                VerticalContentAlignment=VerticalAlignment.Top,ZoomMode=ZoomMode.Disabled,Content=rows
            };
            Place(carouselPanel,scroll,325,100);
            var cropListBtn=ActionButton(carouselPanel,"Crop",540,300,()=> { if(document.SelectedFor(role) is { } sel) _=CropImageAsync(role,sel,true); },Paper,Active,54,29,14,false);
            var addBtn=ActionButton(carouselPanel,"Add Image",604,300,()=>_=AddImagesAsync(role),Paper,Active,80,29,14,false);
            var folderBtn=ActionButton(carouselPanel,"Select Folder",694,300,()=>_=AddFolderAsync(role),Paper,Active,99,29,14,false);
            var removeBtn=ActionButton(carouselPanel,"Remove",804,300,()=> { document.RemoveSelected(role); RefreshCarousel(); },Paper,Inactive,68,29,14,false);
            var activeBtn=ActionButton(carouselPanel,"Set Active",882,300,()=>_=SetSelectedCarouselActiveAsync(role),Paper,Active,72,29,14,false);

            var view=new InlineCarouselView {
                Role=role,Card=card,Surface=bg,Title=titleBlock,SinglePanel=singlePanel,CarouselPanel=carouselPanel,
                StackName=stackName,StackStatus=stackStatus,StackSize=stackSize,StackDate=stackDate,
                Rows=rows,Scroll=scroll,AddImage=addBtn,SelectFolder=folderBtn,RemoveImage=removeBtn,SetActive=activeBtn,CropImage=cropListBtn,Checkbox=cb,AudioCheckbox=audioCb,
                Clip=clip,SingleSlide=singleSlide,CarouselSlide=carouselSlide,
                CurrentHeight=height,TargetHeight=height,CurrentMix=initialChecked?1:0,TargetMix=initialChecked?1:0
            };
            carouselPanel.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,args)=>
            {
                var point=args.GetCurrentPoint(carouselPanel);
                if(point.Properties.IsLeftButtonPressed && IsCarouselBlankClick(view,args.OriginalSource as DependencyObject,point.Position))
                { document.ClearSelection(role); RefreshCarousel(); }
            }),true);
            carousels[role]=view;
        }
        cards[role]=new(card,bg,photo,path,name,size,date,browse,crop,status); Place(wallpaperContent,card,17,def?top:0);
    }
    private WallpaperImage ActiveImageFor(WallpaperRole role)
    {
        if(backendLoaded && (role==WallpaperRole.Default || role==WallpaperRole.Location))
        {
            var activeItem=document.CarouselFor(role).FirstOrDefault(i=>string.Equals(i.DisplayPath,actualWallpaper,StringComparison.OrdinalIgnoreCase));
            if(activeItem!=null) return activeItem;
        }
        return document.ForRole(role);
    }
    private WallpaperImage PreviewImageFor(WallpaperRole role)
    {
        bool carouselOn=role==WallpaperRole.Default?document.DefaultCarouselEnabled:role==WallpaperRole.Location&&document.CarouselEnabled;
        if(carouselOn && document.SelectedFor(role) is { } selected) return selected;
        return ActiveImageFor(role);
    }
    private void RefreshCards()
    {
        foreach(var (role,view) in cards)
        {
            var image=PreviewImageFor(role);
            bool changed=carousels.TryGetValue(role,out var cview) && cview.LastPreviewId!=image.Id;
            if(cview!=null)
            {
                cview.LastPreviewId=image.Id;
                SetCheckVisual(cview.AudioCheckbox,role==WallpaperRole.Default?document.DefaultAudioAllowed:document.LocationAudioAllowed);
            }
            SetPhoto(view.Preview,image,changed && !verification && !capture);
            view.Path.Text=image.DisplayPath; ToolTipService.SetToolTip(view.Path,image.DisplayPath);
            view.Name.Text=role==WallpaperRole.Default?"File name: "+image.Name:"File name:\n"+image.Name; view.Name.TextWrapping=TextWrapping.Wrap;
            view.Size.Text="Size: "+image.SizeText; view.Date.Text="Date modified: "+image.ModifiedText;
            bool browseEnabled=role switch { WallpaperRole.LockScreen=>!document.MatchDefault,WallpaperRole.Location=>!document.CarouselEnabled,WallpaperRole.Default=>!document.DefaultCarouselEnabled,_=>true };
            view.Browse.IsEnabled=browseEnabled;
            view.Crop.IsEnabled=browseEnabled && File.Exists(image.DisplayPath) && !WallpaperMedia.IsVideo(image.DisplayPath);
        }
        SetCheckVisual(matchCheckbox,document.MatchDefault);
        SetCheckVisual(matchHomeCheckbox,document.MatchHomeScreen);
    }
    private void RefreshSelectionVisuals()
    {
        RefreshCards();
        foreach(var (role,view) in carousels)
        {
            var selectedId=document.SelectedIdFor(role);
            var previewImage=PreviewImageFor(role);
            bool previewActive=backendLoaded?string.Equals(previewImage.DisplayPath,actualWallpaper,StringComparison.OrdinalIgnoreCase):previewImage.Id==ActiveImageFor(role).Id;
            view.StackName.Text="File name: "+previewImage.Name;
            view.StackStatus.Text=previewActive?"Active":"Not Active";
            view.StackStatus.Foreground=Brush(previewActive?Active:Inactive);
            view.StackSize.Text="Size: "+previewImage.SizeText;
            view.StackDate.Text="Date modified: "+previewImage.ModifiedText;
            foreach(var (id,surf) in view.RowSurfaces)
                surf.Background=Brush(id==selectedId?"#DFDFF1":Paper);
            var selItem=document.SelectedFor(role);
            bool selected=selItem!=null;
            bool canCrop=selItem!=null && File.Exists(selItem.DisplayPath) && !WallpaperMedia.IsVideo(selItem.DisplayPath);
            view.CropImage.IsEnabled=canCrop;
            ((TextBlock)view.CropImage.Content).Foreground=Brush(canCrop?Active:"#49454F");
            view.CropImage.Opacity=1;
            view.RemoveImage.IsEnabled=selected;view.SetActive.IsEnabled=selected&&!settingActive;
            ((TextBlock)view.RemoveImage.Content).Foreground=Brush(selected?Inactive:"#49454F");
            ((TextBlock)view.SetActive.Content).Foreground=Brush(selected?Active:"#49454F");
            view.RemoveImage.Opacity=1;view.SetActive.Opacity=1;
        }
    }
    private void RefreshCarousel()
    {
        if(draggedImageId!=null)return;
        foreach(var (role,view) in carousels)
        {
            var list=document.CarouselFor(role);
            var selectedId=document.SelectedIdFor(role);
            var activeImage=ActiveImageFor(role);

            view.RowViews.Clear();
            view.RowSurfaces.Clear();
            view.Rows.Children.Clear(); view.Rows.Height=Math.Max(194,list.Count*97);
            for(int i=0;i<list.Count;i++)
            {
                var item=list[i]; double y=i*97;
                var row=new Canvas { Width=624,Height=87 };
                var rowSurface=Surface(row,0,0,624,87,item.Id==selectedId?"#DFDFF1":Paper);
                view.RowSurfaces[item.Id]=rowSurface;
                Photo(row,item,5,5,122,77);
                var name=Text(row,"File name:\n"+item.Name,140,11,width:220,height:40); name.TextTrimming=TextTrimming.CharacterEllipsis;
                bool active=backendLoaded?string.Equals(item.DisplayPath,actualWallpaper,StringComparison.OrdinalIgnoreCase):item.Id==activeImage.Id;
                Text(row,"Status:",140,57); Text(row,active?"Active":"Not Active",190,57,14,active?Active:Inactive);
                Text(row,"Date modified: "+item.ModifiedText,372,11); Text(row,"Size: "+item.SizeText,372,57);
                if(WallpaperMedia.IsVideo(item.DisplayPath))
                    Place(row,new FontIcon { Glyph="\uE767",FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=14,Foreground=Brush("#000000") },474,59);
                var hit=new Button { Width=624,Height=87,Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=new SolidColorBrush(Colors.Transparent),Template=ButtonTemplate(),Content=row,UseSystemFocusVisuals=true };
                AutomationProperties.SetName(hit,"Select "+item.Name); hit.Click+=(_,_)=>SelectCarouselImage(role,item.Id);
                AttachPressAnimation(hit,0.985);
                var container=new Canvas { Width=624,Height=87,Background=new SolidColorBrush(Colors.Transparent) };
                Place(container,hit,0,0);Place(view.Rows,container,7,y);
                AttachCarouselGrip(view,container,item.Id);
                IconAsset(view.Rows,"Divider.png",19,y+92,598,0.25);
            }
            if(list.Count==0) Text(view.Rows,"Add an image or video to start your carousel.",17,20);
        }
        RefreshSelectionVisuals();
    }
    private bool IsInsideAnyCarouselInteraction(DependencyObject? source)
    {
        for(var current=source;current!=null;current=VisualTreeHelper.GetParent(current))
        {
            if(current is CarouselGrip or ScrollBar) return true;
            if(current is Button btn)
            {
                foreach(var view in carousels.Values)
                    if(btn==view.AddImage || btn==view.SelectFolder || btn==view.RemoveImage || btn==view.SetActive || btn==view.CropImage || VisualTreeHelper.GetParent(btn) is Canvas c && view.RowViews.Values.Any(v=>v.Row==c))
                        return true;
            }
        }
        return false;
    }
    private bool IsCarouselBlankClick(InlineCarouselView view,DependencyObject? source,Windows.Foundation.Point point)
    {
        if(point.X<325 || point.X>963 || point.Y<95 || point.Y>336)return false;
        for(var current=source;current!=null && current!=view.CarouselPanel;current=VisualTreeHelper.GetParent(current))
            if(current is ButtonBase or ScrollBar or CarouselGrip)return false;
        return true;
    }
    private void SelectCarouselImage(WallpaperRole role,string id)
    {
        document.SelectImage(id,role);
        RefreshSelectionVisuals();
        if(carousels.TryGetValue(role,out var view) && view.RowViews.TryGetValue(id,out var rv) && !verification && !capture)
        {
            rv.Row.RenderTransformOrigin=new Point(0.5,0.5);
            var scale=rv.Row.RenderTransform as ScaleTransform ?? new ScaleTransform();
            rv.Row.RenderTransform=scale;
            scale.ScaleX=0.982; scale.ScaleY=0.982;
            var sb=new Storyboard();
            var ease=new BackEase { EasingMode=EasingMode.EaseOut,Amplitude=0.35 };
            var dur=TimeSpan.FromMilliseconds(210);
            foreach(string prop in new[]{"ScaleX","ScaleY"})
            {
                var a=new DoubleAnimation { To=1.0,Duration=dur,EasingFunction=ease };
                Storyboard.SetTarget(a,scale); Storyboard.SetTargetProperty(a,prop); sb.Children.Add(a);
            }
            sb.Begin();
        }
    }
    private void RefreshLayout(bool animate=true)
    {
        if(!document.AnyCarouselEnabled) FinishCarouselDrag(true);

        double y=0;
        if(cards.TryGetValue(WallpaperRole.Default,out var defCard) && carousels.TryGetValue(WallpaperRole.Default,out var defCarousel))
        {
            bool on=document.DefaultCarouselEnabled;
            double h=on?353:252;
            defCarousel.TargetHeight=h;
            defCarousel.TargetMix=on?1:0;
            defCarousel.SinglePanel.Visibility=Visibility.Visible;
            defCarousel.CarouselPanel.Visibility=Visibility.Visible;
            defCarousel.SinglePanel.IsHitTestVisible=!on;
            defCarousel.CarouselPanel.IsHitTestVisible=on;
            SetCheckVisual(defCarousel.Checkbox,on);
            defCard.Browse.IsEnabled=!on;
            Canvas.SetTop(defCard.Card,y);
            y+=h+16;
        }
        lockTopTarget=y;
        y+=286+16;
        locTopTarget=y;
        if(cards.TryGetValue(WallpaperRole.Location,out var locCard) && carousels.TryGetValue(WallpaperRole.Location,out var locCarousel))
        {
            bool on=document.CarouselEnabled;
            double h=on?353:271;
            locCarousel.TargetHeight=h;
            locCarousel.TargetMix=on?1:0;
            locCarousel.Title.Text=on?"Location Based Carousel":"Location Based Wallpaper";
            locCarousel.SinglePanel.Visibility=Visibility.Visible;
            locCarousel.CarouselPanel.Visibility=Visibility.Visible;
            locCarousel.SinglePanel.IsHitTestVisible=!on;
            locCarousel.CarouselPanel.IsHitTestVisible=on;
            SetCheckVisual(locCarousel.Checkbox,on);
            locCard.Browse.IsEnabled=!on;
            y+=h+16;
        }
        mapTopTarget=y;
        contentHeightTarget=y+271;
        if(contentHeightTarget>wallpaperContent.Height) wallpaperContent.Height=contentHeightTarget;
        rotationMixTarget=document.AnyCarouselEnabled?1:0;
        if(rotationButton!=null) rotationButton.IsHitTestVisible=document.AnyCarouselEnabled;

        if(!animate || verification || capture)
        {
            SnapLayoutToTargets();
            return;
        }
        if(!layoutAnimating)
        {
            layoutAnimating=true;
            lastRenderTick=Stopwatch.GetTimestamp();
            CompositionTarget.Rendering+=OnLayoutRender;
        }
    }
    private void SnapLayoutToTargets()
    {
        layoutAnimating=false;
        CompositionTarget.Rendering-=OnLayoutRender;
        foreach(var view in carousels.Values) { view.CurrentHeight=view.TargetHeight; view.CurrentMix=view.TargetMix; }
        lockTopCurrent=lockTopTarget; locTopCurrent=locTopTarget; mapTopCurrent=mapTopTarget;
        contentHeightCurrent=contentHeightTarget; rotationMixCurrent=rotationMixTarget;
        ApplyLayoutFrame(true);
    }
    private void OnLayoutRender(object? sender,object e)
    {
        if(closed) { layoutAnimating=false; CompositionTarget.Rendering-=OnLayoutRender; return; }
        long now=Stopwatch.GetTimestamp();
        double dt=Math.Clamp((now-lastRenderTick)/(double)Stopwatch.Frequency,0.001,0.05);
        lastRenderTick=now;
        double t=1.0-Math.Exp(-11.5*dt);
        bool settled=true;
        double Step(double cur,double tgt,double eps)
        {
            double next=cur+(tgt-cur)*t;
            if(Math.Abs(tgt-next)<=eps) return tgt;
            settled=false; return next;
        }
        foreach(var view in carousels.Values)
        {
            view.CurrentHeight=Step(view.CurrentHeight,view.TargetHeight,0.05);
            view.CurrentMix=Step(view.CurrentMix,view.TargetMix,0.003);
        }
        lockTopCurrent=Step(lockTopCurrent,lockTopTarget,0.05);
        locTopCurrent=Step(locTopCurrent,locTopTarget,0.05);
        mapTopCurrent=Step(mapTopCurrent,mapTopTarget,0.05);
        contentHeightCurrent=contentHeightTarget;
        rotationMixCurrent=Step(rotationMixCurrent,rotationMixTarget,0.003);

        ApplyLayoutFrame(settled);
        if(settled) { layoutAnimating=false; CompositionTarget.Rendering-=OnLayoutRender; }
    }
    private void ApplyLayoutFrame(bool settled)
    {
        foreach(var view in carousels.Values)
        {
            view.Surface.Height=view.CurrentHeight;
            view.Clip.Rect=new Rect(0,0,980,view.CurrentHeight);
            double mix=view.CurrentMix;
            view.SinglePanel.Opacity=Math.Clamp(1.0-mix*1.45,0,1);
            view.SingleSlide.Y=-mix*12.0;
            view.CarouselPanel.Opacity=Math.Clamp((mix-0.1)/0.9,0,1);
            view.CarouselSlide.Y=(1.0-mix)*12.0;
            if(settled)
            {
                view.SinglePanel.Visibility=view.TargetMix<0.5?Visibility.Visible:Visibility.Collapsed;
                view.CarouselPanel.Visibility=view.TargetMix>=0.5?Visibility.Visible:Visibility.Collapsed;
            }
        }
        if(lockSlide!=null) lockSlide.Y=lockTopCurrent;
        if(locSlide!=null) locSlide.Y=locTopCurrent;
        if(mapSlide!=null) mapSlide.Y=mapTopCurrent;
        if(settled) wallpaperContent.Height=contentHeightTarget;
        if(rotationButton!=null)
        {
            rotationButton.Opacity=rotationMixCurrent;
            if(rotationSlide!=null) rotationSlide.Y=(1.0-rotationMixCurrent)*-8.0;
            rotationButton.Visibility=rotationMixCurrent>0.01?Visibility.Visible:Visibility.Collapsed;
        }
    }
    private void ShowAnimatedDropdown<T>(Button anchor,Image? arrowIcon,double width,IReadOnlyList<(T Value,string Label)> options,T current,Action<T> onSelect)
    {
        var presenterStyle=new Style(typeof(FlyoutPresenter));
        presenterStyle.Setters.Add(new Setter(Control.BackgroundProperty,Brush(Paper)));
        presenterStyle.Setters.Add(new Setter(Control.BorderBrushProperty,Brush("#DFDFF1")));
        presenterStyle.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));
        presenterStyle.Setters.Add(new Setter(Control.CornerRadiusProperty,new CornerRadius(14)));
        presenterStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(6)));
        presenterStyle.Setters.Add(new Setter(FrameworkElement.MinWidthProperty,width));

        var stack=new StackPanel { Spacing=2 };
        var slide=new TranslateTransform { Y=-10 };
        var scale=new ScaleTransform { ScaleX=0.96,ScaleY=0.96 };
        var group=new TransformGroup(); group.Children.Add(scale); group.Children.Add(slide);
        var container=new Grid { Opacity=0,RenderTransformOrigin=new Point(0.5,0),RenderTransform=group };
        container.Children.Add(stack);

        var flyout=new Flyout { FlyoutPresenterStyle=presenterStyle,Placement=FlyoutPlacementMode.BottomEdgeAlignedRight,Content=container };
        foreach(var (val,label) in options)
        {
            bool isSelected=EqualityComparer<T>.Default.Equals(val,current);
            var itemBtn=new Button {
                Width=width-14,Height=34,Padding=new Thickness(10,0,10,0),BorderThickness=new Thickness(0),
                Background=Brush(isSelected?"#DFDFF1":Paper),CornerRadius=new CornerRadius(8),
                HorizontalContentAlignment=HorizontalAlignment.Left,UseSystemFocusVisuals=true,
                Content=new TextBlock { Text=label,FontFamily=inter,FontSize=14,FontWeight=isSelected?FontWeights.SemiBold:FontWeights.Light,Foreground=Brush(Navy) }
            };
            AttachPressAnimation(itemBtn,0.96);
            itemBtn.PointerEntered+=(_,_)=>{ if(!isSelected) itemBtn.Background=Brush("#EBEBF9"); };
            itemBtn.PointerExited+=(_,_)=>{ if(!isSelected) itemBtn.Background=Brush(Paper); };
            itemBtn.Click+=(_,_)=>{ onSelect(val); flyout.Hide(); };
            stack.Children.Add(itemBtn);
        }
        void AnimateArrow(double angle)
        {
            if(arrowIcon?.RenderTransform is RotateTransform rot)
            {
                var sb=new Storyboard();
                var anim=new DoubleAnimation { To=angle,Duration=TimeSpan.FromMilliseconds(200),EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut } };
                Storyboard.SetTarget(anim,rot); Storyboard.SetTargetProperty(anim,"Angle");
                sb.Children.Add(anim); sb.Begin();
            }
        }
        flyout.Opened+=(_,_)=>
        {
            AnimateArrow(180);
            var sb=new Storyboard();
            var ease=new CubicEase { EasingMode=EasingMode.EaseOut };
            var dur=TimeSpan.FromMilliseconds(210);
            void Add(DependencyObject target,string prop,double to) { var a=new DoubleAnimation { To=to,Duration=dur,EasingFunction=ease }; Storyboard.SetTarget(a,target); Storyboard.SetTargetProperty(a,prop); sb.Children.Add(a); }
            Add(container,"Opacity",1); Add(slide,"Y",0); Add(scale,"ScaleX",1); Add(scale,"ScaleY",1);
            sb.Begin();
        };
        flyout.Closed+=(_,_)=>AnimateArrow(0);
        flyout.ShowAt(anchor);
    }
    private FileOpenPicker WallpaperPicker(WallpaperRole role)=>ImagePicker(true);
    private FileOpenPicker ImagePicker(bool allowVideo=true)
    {
        var picker=new FileOpenPicker { SuggestedStartLocation=PickerLocationId.PicturesLibrary,ViewMode=PickerViewMode.Thumbnail };
        foreach(var extension in new[]{".jpg",".jpeg",".png",".bmp",".gif",".tif",".tiff",".webp"}) picker.FileTypeFilter.Add(extension);
        if(allowVideo)foreach(var extension in WallpaperMedia.VideoExtensions)picker.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this)); return picker;
    }
    private async Task<WallpaperImage> ReadImageAsync(StorageFile file)
    {
        if(WallpaperMedia.IsVideo(file.Path))
        {
            string poster=await WallpaperMedia.EnsurePosterAsync(file.Path);
            var videoFile=new FileInfo(file.Path);
            return new(file.Path.ToUpperInvariant(),file.Name,file.Path,new Uri(poster).AbsoluteUri,$"{videoFile.Length/1048576.0:0.##}MB",videoFile.LastWriteTime.ToString("dd-MM-yyyy"));
        }
        using var stream=await file.OpenReadAsync(); var decoder=await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        if(decoder.PixelWidth==0 || decoder.PixelHeight==0) throw new InvalidDataException("This file has no image pixels.");
        stream.Seek(0); var source=new BitmapImage { DecodePixelWidth=640 }; await source.SetSourceAsync(stream);
        var properties=await file.GetBasicPropertiesAsync(); string id=file.Path.ToUpperInvariant(); imageCache[id]=source;
        return new(id,file.Name,file.Path,new Uri(file.Path).AbsoluteUri,
            properties.Size>=1048576?$"{properties.Size/1048576.0:0.##}MB":$"{properties.Size/1024.0:0.##}KB",properties.DateModified.ToLocalTime().ToString("dd-MM-yyyy"));
    }
    private async Task BrowseAsync(WallpaperRole role)
    {
        if(pickerOpen || role==WallpaperRole.LockScreen && document.MatchDefault || role==WallpaperRole.Location && document.CarouselEnabled || role==WallpaperRole.Default && document.DefaultCarouselEnabled) return; pickerOpen=true;
        try { var file=await WallpaperPicker(role).PickSingleFileAsync(); if(file==null) return; document.ChooseImage(role,await ReadImageAsync(file)); RefreshCards(); RefreshCarousel(); }
        catch(Exception ex) { await ShowErrorAsync("Unable to open image",ex.Message); } finally { pickerOpen=false; }
    }
    private async Task AddImagesAsync(WallpaperRole role)
    {
        if(pickerOpen) return; pickerOpen=true;
        try { foreach(var file in await ImagePicker(true).PickMultipleFilesAsync()) document.AddImage(await ReadImageAsync(file),role); RefreshCarousel(); }
        catch(Exception ex) { await ShowErrorAsync("Unable to add image",ex.Message); } finally { pickerOpen=false; }
    }
    private async Task AddFolderAsync(WallpaperRole role)
    {
        if(pickerOpen) return; pickerOpen=true;
        try
        {
            var picker=new FolderPicker { SuggestedStartLocation=PickerLocationId.PicturesLibrary }; picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            var folder=await picker.PickSingleFolderAsync(); if(folder==null) return; int failed=0;
            foreach(var file in await folder.GetFilesAsync())
            {
                string ext=file.FileType.ToLowerInvariant();
                if(!new[]{".jpg",".jpeg",".png",".bmp",".gif",".tif",".tiff",".webp"}.Contains(ext) && !WallpaperMedia.VideoExtensions.Contains(ext)) continue;
                try { document.AddImage(await ReadImageAsync(file),role); } catch { failed++; }
            }
            RefreshCarousel(); if(failed>0) await ShowErrorAsync("Some files could not be opened",$"Added the readable files. Skipped {failed} unreadable file(s).");
        }
        catch(Exception ex) { await ShowErrorAsync("Unable to open folder",ex.Message); } finally { pickerOpen=false; }
    }
    private async Task ShowErrorAsync(string title,string message)
    {
        if(closed) return;
        await new ContentDialog { XamlRoot=artboard.XamlRoot,Title=title,Content=message,CloseButtonText="OK",RequestedTheme=ElementTheme.Light }.ShowAsync();
    }
}
