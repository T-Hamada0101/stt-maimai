namespace Maimai.VoiceInputIme.Tests;

public sealed class AboutWindowTests
{
    [Fact]
    public async Task UnconfiguredBuildDoesNotReportUpToDate()
    {
        Assert.Contains("設定されていません",
            await AboutWindow.CheckAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())));
    }

    [Fact]
    public void AboutShowsEmbeddedLicenseAndSwitchesEntries()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var window = new AboutWindow();
                var layout = Assert.IsType<TableLayoutPanel>(window.Controls[0]);
                var body = layout.Controls.OfType<TextBox>().Single();
                var selector = layout.Controls.OfType<ComboBox>().Single();
                var license = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LICENSE"));
                Assert.Contains("MIT License", license);
                Assert.Equal(license.ReplaceLineEndings(), body.Text);
                selector.SelectedIndex = 1;
                Assert.Contains("Haas", selector.Text);
                Assert.DoesNotContain("stt-maimai contributors", body.Text);
                selector.SelectedIndex = 0;
                Assert.Equal(license.ReplaceLineEndings(), body.Text);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(error);
    }
}
