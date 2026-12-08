using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace WallpaperStudio;

public sealed partial class MainWindow
{
    private (int Width, int Height) GetCurrentScreenResolution()
    {
        try
        {
            var bounds=DisplayArea.GetFromWindowId(AppWindow.Id,DisplayAreaFallback.Primary).OuterBounds;
            if(bounds.Width>0 && bounds.Height>0) return (bounds.Width,bounds.Height);
        } catch { }
        return (1920,1080);
    }

    private async Task CropImageAsync(WallpaperRole role,WallpaperImage targetImage,bool isCarouselItem)
    {
        if(pickerOpen || closed) return;
        if(string.IsNullOrWhiteSpace(targetImage.DisplayPath) || !File.Exists(targetImage.DisplayPath) || WallpaperMedia.IsVideo(targetImage.DisplayPath))
        {
            await ShowErrorAsync("Cannot crop file","Select an existing still image to crop.");
            return;
        }

        pickerOpen=true;
        try
        {
            var (screenW,screenH)=GetCurrentScreenResolution();
            double targetAspect=(double)screenW/screenH;

            StorageFile srcFile=await StorageFile.GetFileFromPathAsync(targetImage.DisplayPath);
            uint pixelW,pixelH;
            var previewBitmap=new BitmapImage();
            using(var stream=await srcFile.OpenReadAsync())
            {
                var decoder=await BitmapDecoder.CreateAsync(stream);
                pixelW=decoder.PixelWidth;
                pixelH=decoder.PixelHeight;
                if(pixelW==0 || pixelH==0) throw new InvalidDataException("Image has zero dimensions.");
                stream.Seek(0);
                previewBitmap.DecodePixelWidth=(int)Math.Min(pixelW,1280);
                await previewBitmap.SetSourceAsync(stream);
            }

            const double stageW=640, stageH=380;
            double imgAspect=(double)pixelW/pixelH;
            double dispW,dispH;
            if(imgAspect>stageW/stageH) { dispW=stageW; dispH=stageW/imgAspect; }
            else { dispH=stageH; dispW=stageH*imgAspect; }
            double dispX=(stageW-dispW)/2.0, dispY=(stageH-dispH)/2.0;

            double maxCropW=Math.Min(dispW,dispH*targetAspect);
            double maxCropH=maxCropW/targetAspect;
            double minCropW=Math.Min(maxCropW,48.0);

            double cropW=maxCropW, cropH=maxCropH;
            double cropX=dispX+(dispW-cropW)/2.0;
            double cropY=dispY+(dispH-cropH)/2.0;

            var stage=new Canvas { Width=stageW,Height=stageH,Background=Brush("#14141A"),Clip=new RectangleGeometry { Rect=new Rect(0,0,stageW,stageH) } };
            var img=new Image { Width=dispW,Height=dispH,Source=previewBitmap,Stretch=Stretch.Fill };
            Place(stage,img,dispX,dispY);

            var maskBrush=new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(155,10,10,16));
            var maskTop=new Border { Background=maskBrush,IsHitTestVisible=false };
            var maskBottom=new Border { Background=maskBrush,IsHitTestVisible=false };
            var maskLeft=new Border { Background=maskBrush,IsHitTestVisible=false };
            var maskRight=new Border { Background=maskBrush,IsHitTestVisible=false };
            stage.Children.Add(maskTop); stage.Children.Add(maskBottom); stage.Children.Add(maskLeft); stage.Children.Add(maskRight);

            var cropBox=new Grid {
                BorderBrush=Brush("#FFFFFF"),BorderThickness=new Thickness(2),
                Background=new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(1,255,255,255))
            };
            // Subtle rule-of-thirds guides
            var guideBrush=new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(85,255,255,255));
            var guideGrid=new Grid { IsHitTestVisible=false };
            for(int i=0;i<3;i++) { guideGrid.ColumnDefinitions.Add(new ColumnDefinition()); guideGrid.RowDefinitions.Add(new RowDefinition()); }
            for(int c=1;c<3;c++) { var line=new Border { Width=1,Background=guideBrush,HorizontalAlignment=HorizontalAlignment.Left }; Grid.SetColumn(line,c); Grid.SetRowSpan(line,3); guideGrid.Children.Add(line); }
            for(int r=1;r<3;r++) { var line=new Border { Height=1,Background=guideBrush,VerticalAlignment=VerticalAlignment.Top }; Grid.SetRow(line,r); Grid.SetColumnSpan(line,3); guideGrid.Children.Add(line); }
            cropBox.Children.Add(guideGrid);
            stage.Children.Add(cropBox);

            Border MakeHandle() => new() { Width=14,Height=14,CornerRadius=new CornerRadius(3),Background=Brush("#FFFFFF"),BorderBrush=Brush("#0E2058"),BorderThickness=new Thickness(1.5) };
            var hTL=MakeHandle(); var hTR=MakeHandle(); var hBL=MakeHandle(); var hBR=MakeHandle();
            stage.Children.Add(hTL); stage.Children.Add(hTR); stage.Children.Add(hBL); stage.Children.Add(hBR);

            var infoText=new TextBlock { FontFamily=inter,FontSize=12,Foreground=Brush("#49454F") };
            var sizeSlider=new Slider { Minimum=20,Maximum=100,Value=100,Width=240,VerticalAlignment=VerticalAlignment.Center };
            bool updatingSlider=false;

            void SyncVisuals()
            {
                cropW=Math.Clamp(cropW,minCropW,maxCropW);
                cropH=cropW/targetAspect;
                cropX=Math.Clamp(cropX,dispX,dispX+dispW-cropW);
                cropY=Math.Clamp(cropY,dispY,dispY+dispH-cropH);

                Canvas.SetLeft(cropBox,cropX); Canvas.SetTop(cropBox,cropY);
                cropBox.Width=cropW; cropBox.Height=cropH;

                Canvas.SetLeft(maskTop,0); Canvas.SetTop(maskTop,0); maskTop.Width=stageW; maskTop.Height=Math.Max(0,cropY);
                Canvas.SetLeft(maskBottom,0); Canvas.SetTop(maskBottom,cropY+cropH); maskBottom.Width=stageW; maskBottom.Height=Math.Max(0,stageH-(cropY+cropH));
                Canvas.SetLeft(maskLeft,0); Canvas.SetTop(maskLeft,cropY); maskLeft.Width=Math.Max(0,cropX); maskLeft.Height=cropH;
                Canvas.SetLeft(maskRight,cropX+cropW); Canvas.SetTop(maskRight,cropY); maskRight.Width=Math.Max(0,stageW-(cropX+cropW)); maskRight.Height=cropH;

                void PutHandle(Border h,double hx,double hy) { Canvas.SetLeft(h,hx-7); Canvas.SetTop(h,hy-7); }
                PutHandle(hTL,cropX,cropY); PutHandle(hTR,cropX+cropW,cropY);
                PutHandle(hBL,cropX,cropY+cropH); PutHandle(hBR,cropX+cropW,cropY+cropH);

                int outW=Math.Max(1,(int)Math.Round(cropW/dispW*pixelW));
                int outH=Math.Max(1,(int)Math.Round(cropH/dispH*pixelH));
                infoText.Text=$"Screen ratio: {screenW} × {screenH}   ·   Selection: {outW} × {outH} px";

                updatingSlider=true;
                sizeSlider.Value=Math.Clamp(cropW/maxCropW*100.0,20,100);
                updatingSlider=false;
            }
            SyncVisuals();

            string? dragMode=null;
            Point dragStart=default;
            double startX=0,startY=0,startW=0,startH=0;

            void StartDrag(string mode,PointerRoutedEventArgs e,UIElement cap)
            {
                dragMode=mode;
                dragStart=e.GetCurrentPoint(stage).Position;
                startX=cropX; startY=cropY; startW=cropW; startH=cropH;
                cap.CapturePointer(e.Pointer);
                e.Handled=true;
            }
            cropBox.PointerPressed+=(_,e)=>StartDrag("move",e,cropBox);
            hTL.PointerPressed+=(_,e)=>StartDrag("tl",e,hTL);
            hTR.PointerPressed+=(_,e)=>StartDrag("tr",e,hTR);
            hBL.PointerPressed+=(_,e)=>StartDrag("bl",e,hBL);
            hBR.PointerPressed+=(_,e)=>StartDrag("br",e,hBR);

            void OnStageMove(object _,PointerRoutedEventArgs e)
            {
                if(dragMode==null)return;
                var pt=e.GetCurrentPoint(stage).Position;
                double dx=pt.X-dragStart.X, dy=pt.Y-dragStart.Y;
                if(dragMode=="move")
                {
                    cropX=startX+dx; cropY=startY+dy;
                }
                else
                {
                    double newW=startW;
                    if(dragMode is "br" or "tr") newW=startW+dx;
                    else if(dragMode is "bl" or "tl") newW=startW-dx;
                    double newH=newW/targetAspect;
                    newW=Math.Clamp(newW,minCropW,maxCropW);
                    newH=newW/targetAspect;

                    if(dragMode=="tl") { cropX=startX+(startW-newW); cropY=startY+(startH-newH); }
                    else if(dragMode=="tr") { cropX=startX; cropY=startY+(startH-newH); }
                    else if(dragMode=="bl") { cropX=startX+(startW-newW); cropY=startY; }
                    else { cropX=startX; cropY=startY; }
                    cropW=newW; cropH=newH;
                }
                SyncVisuals();
            }
            void OnStageUp(object _,PointerRoutedEventArgs e)
            {
                if(dragMode==null)return;
                dragMode=null;
                cropBox.ReleasePointerCaptures(); hTL.ReleasePointerCaptures(); hTR.ReleasePointerCaptures(); hBL.ReleasePointerCaptures(); hBR.ReleasePointerCaptures();
            }
            stage.PointerMoved+=OnStageMove;
            stage.PointerReleased+=OnStageUp;
            stage.PointerCanceled+=OnStageUp;

            sizeSlider.ValueChanged+=(_,e)=>
            {
                if(updatingSlider)return;
                double cx=cropX+cropW/2.0, cy=cropY+cropH/2.0;
                cropW=Math.Clamp(maxCropW*(e.NewValue/100.0),minCropW,maxCropW);
                cropH=cropW/targetAspect;
                cropX=cx-cropW/2.0; cropY=cy-cropH/2.0;
                SyncVisuals();
            };

            var resetBtn=new Button { Content="Reset",Padding=new Thickness(12,6,12,6) };
            resetBtn.Click+=(_,_)=> { cropW=maxCropW; cropH=maxCropH; cropX=dispX+(dispW-cropW)/2.0; cropY=dispY+(dispH-cropH)/2.0; SyncVisuals(); };

            var controls=new StackPanel { Orientation=Orientation.Horizontal,Spacing=12,Margin=new Thickness(0,8,0,0) };
            controls.Children.Add(new TextBlock { Text="Size:",FontFamily=inter,FontSize=13,VerticalAlignment=VerticalAlignment.Center });
            controls.Children.Add(sizeSlider);
            controls.Children.Add(resetBtn);

            var root=new StackPanel { Spacing=8 };
            root.Children.Add(infoText);
            root.Children.Add(new Border { CornerRadius=new CornerRadius(10),Child=stage });
            root.Children.Add(controls);

            var dialog=new ContentDialog {
                XamlRoot=artboard.XamlRoot,
                Title="Crop Wallpaper to Screen Resolution",
                Content=root,
                PrimaryButtonText="Save Crop",
                CloseButtonText="Cancel",
                DefaultButton=ContentDialogButton.Primary,
                RequestedTheme=ElementTheme.Light
            };
            dialog.Resources["ContentDialogMaxWidth"]=740d;

            if(await dialog.ShowAsync()!=ContentDialogResult.Primary) return;

            uint px=Math.Clamp((uint)Math.Round((cropX-dispX)/dispW*pixelW),0,pixelW-1);
            uint py=Math.Clamp((uint)Math.Round((cropY-dispY)/dispH*pixelH),0,pixelH-1);
            uint pw=Math.Clamp((uint)Math.Round(cropW/dispW*pixelW),1,pixelW-px);
            uint ph=Math.Clamp((uint)Math.Round(cropH/dispH*pixelH),1,pixelH-py);

            string croppedDir=Path.Combine(DataDirectory,"Cropped");
            Directory.CreateDirectory(croppedDir);
            string ext=Path.GetExtension(targetImage.DisplayPath).ToLowerInvariant();
            bool isJpg=ext is ".jpg" or ".jpeg";
            string outExt=isJpg?".jpg":".png";
            string baseName=Path.GetFileNameWithoutExtension(targetImage.Name);
            string outPath=Path.Combine(croppedDir,$"{baseName}_{screenW}x{screenH}_{Guid.NewGuid().ToString("N")[..8]}{outExt}");

            using(var inStream=await srcFile.OpenReadAsync())
            {
                var decoder=await BitmapDecoder.CreateAsync(inStream);
                using var mem=new Windows.Storage.Streams.InMemoryRandomAccessStream();
                var encoderId=isJpg?BitmapEncoder.JpegEncoderId:BitmapEncoder.PngEncoderId;
                var encoder=await BitmapEncoder.CreateForTranscodingAsync(mem,decoder);
                if(isJpg)
                {
                    // Re-encode with explicit bounds using a fresh encoder if needed
                }
                encoder.BitmapTransform.Bounds=new BitmapBounds { X=px,Y=py,Width=pw,Height=ph };
                await encoder.FlushAsync();
                mem.Seek(0);
                using var outStream=File.Create(outPath);
                await mem.AsStreamForRead().CopyToAsync(outStream);
            }

            var croppedFile=await StorageFile.GetFileFromPathAsync(outPath);
            var croppedImage=await ReadImageAsync(croppedFile);
            if(isCarouselItem) document.ReplaceImage(targetImage,croppedImage,role);
            else document.ChooseImage(role,croppedImage);
            RefreshCards(); RefreshCarousel();
        }
        catch(Exception ex)
        {
            await ShowErrorAsync("Unable to crop image",ex.Message);
        }
        finally
        {
            pickerOpen=false;
        }
    }
}
