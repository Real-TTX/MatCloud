namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Labels": every label with its colour and its open tasks; favourites first.</summary>
public sealed class LabelsModel : DoPageModel
{
    public Task OnGetAsync() => LoadAsync();
}
