using System.Windows.Media;
using System.Windows.Media.Imaging;
using VolturaWeekNumber.Features.Icon;
using VolturaWeekNumber.Features.Settings;
using Xunit;

namespace VolturaWeekNumber.Tests;

public sealed class IconTests
{
    private static readonly bool[] Themes = [false, true];

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    public void SmallTrayDigitsLeaveSpaceBetweenInkAndFrame(int size)
    {
        var appearance = new IconAppearance(Colors.Black, Colors.White);
        var pixels = new byte[size * size * 4];

        foreach (var week in Enumerable.Range(1, 56))
        {
            var image = CalendarIconRenderer.Render(week, size, appearance);

            image.CopyPixels(pixels, size * 4, 0);

            var clearAbove = false;
            var hasInk = false;
            var clearBelow = false;

            for (var y = (int)Math.Round(size * .29) + 1; y < size - 2; y++)
            {
                var min = Enumerable.Range(3, size - 6).Min(x => pixels[(y * size + x) * 4]);

                if (min >= 220)
                {
                    clearAbove = true;
                    clearBelow = hasInk;
                }
                else if (min < 80)
                {
                    hasInk = clearAbove;
                    clearBelow = false;
                }
            }

            Assert.True(hasInk && clearBelow, $"Week {week:D2} at {size}px");
        }
    }

    [Fact]
    public void EveryWeekAndResolutionRendersAndIcoHasEveryFrame()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var dark in Themes)
                {
                    foreach (
                        var week in Enumerable.Range(1, 56).Select(week => (int?)week).Append(null)
                    )
                    {
                        var bytes = CalendarIconRenderer.EncodeIco(
                            week,
                            IconAppearance.Resolve(new AppSettings(), dark)
                        );

                        Assert.Equal(12, BitConverter.ToUInt16(bytes, 4));

                        for (var i = 0; i < CalendarIconRenderer.Sizes.Count; i++)
                        {
                            var length = BitConverter.ToInt32(bytes, 6 + i * 16 + 8);
                            var offset = BitConverter.ToInt32(bytes, 6 + i * 16 + 12);
                            using var stream = new MemoryStream(bytes, offset, length);
                            var image = BitmapFrame.Create(
                                stream,
                                BitmapCreateOptions.None,
                                BitmapCacheOption.OnLoad
                            );

                            Assert.Equal(CalendarIconRenderer.Sizes[i], image.PixelWidth);
                            Assert.Equal(image.PixelWidth, image.PixelHeight);
                        }
                    }
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
