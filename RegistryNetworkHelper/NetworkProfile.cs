using System.ComponentModel;
using System.Reflection;

namespace RegistryNetworkHelper;

public enum NetworkCategory
{
    [Description("Общедоступная (Public)")]
    Public = 0,

    [Description("Частная (Private)")]
    Private = 1,

    [Description("Доменная (DomainAuthenticated)")]
    DomainAuthenticated = 2
}

public class NetworkProfile : INotifyPropertyChanged
{
    public string Id          { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public string Description { get; set; } = "";

    private NetworkCategory _category;
    public NetworkCategory Category
    {
        get => _category;
        set
        {
            if (_category != value)
            {
                _category = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Category)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryString)));
            }
        }
    }

    /// <summary>
    /// Возвращает русское описание категории (из атрибута Description).
    /// </summary>
    public string CategoryString => Category.GetDescription();

    public event PropertyChangedEventHandler? PropertyChanged;
}