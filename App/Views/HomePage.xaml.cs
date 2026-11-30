using EmberInstaller.Services;

namespace EmberInstaller.Views;

public partial class HomePage : ContentPage
{
    public HomePage()
    {
        InitializeComponent();
        var config = Game.Config;
        TitleLabel.Text = $"{config.ModName} Installer";
        SubtitleLabel.Text = config.GameName;
        AddRow("Game", config.PackageName);
        AddRow("Releases", $"{config.Releases.Owner}/{config.Releases.Repository}");
        AddRow("Lime Loader folder", config.LimeBase);
    }

    private void AddRow(string name, string value)
    {
        StatusList.Add(new Label
        {
            FormattedText = new FormattedString
            {
                Spans =
                {
                    new Span { Text = name + "   ", TextColor = (Color)Application.Current!.Resources["MidGray"] },
                    new Span { Text = value, TextColor = (Color)Application.Current!.Resources["LightGray"] },
                },
            },
        });
    }
}
