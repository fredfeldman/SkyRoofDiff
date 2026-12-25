using System.Collections;
using System.ComponentModel;
using System.Globalization;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows.Media;

  public enum PropertyKind { Category, Group, Check, Choice, Text, Password, Color, Flags, Collection }

  // a value that a property may have
  public class PropertyChoice(object? value, string text)
  {
    public object? Value { get; } = value;
    public string Text { get; } = text;
    public override string ToString() => Text;
  }




  // A row of PropertyTable: a property of an object, or a category of properties
  public class PropertyRow : INotifyPropertyChanged
  {
    private readonly PropertyDescriptor? Property;
    private readonly object? Owner;
    private bool isExpanded;
    private IReadOnlyList<PropertyChoice>? choices;
    private bool AreChoicesLoaded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public PropertyKind Kind { get; }
    public string Name { get; }
    public string Description { get; } = "";
    public int Level { get; }
    public double Indent => Level * 14;

    // the class and the name of the property, such as SkyRoof.UserSettings.Call
    public string Id { get; } = "";

    public IReadOnlyList<PropertyRow> Children { get; } = [];
    public bool HasChildren => Children.Count > 0;
    public bool IsExpanded { get => isExpanded; set { isExpanded = value; Notify(nameof(IsExpanded)); } }

    public PropertyRow(string category, IEnumerable<PropertyRow> children)
    {
      Kind = PropertyKind.Category;
      Name = category;
      Children = children.ToArray();
      isExpanded = true;
    }

    private PropertyRow(object owner, PropertyDescriptor property, int level)
    {
      Owner = owner;
      Property = property;
      Level = level;
      Name = property.DisplayName;
      Description = property.Description ?? "";
      Id = $"{owner.GetType().FullName}.{property.Name}";
      Kind = GetKind();

      if (Kind == PropertyKind.Group) Children = CreateRows(Value!, level + 1);
    }

    // in the order of declaration
    public static PropertyRow[] CreateRows(object owner, int level = 0)
    {
      return TypeDescriptor.GetProperties(owner, [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()
        .Select(property => new PropertyRow(owner, property, level))
        .ToArray();
    }

    // sorted by the name, in the sorted categories
    public static PropertyRow[] CreateCategories(object owner)
    {
      return TypeDescriptor.GetProperties(owner, [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()
        .GroupBy(property => property.Category).OrderBy(group => group.Key)
        .Select(group => new PropertyRow(group.Key, group.Select(property => new PropertyRow(owner, property, 0)).OrderBy(row => row.Name)))
        .ToArray();
    }

    private PropertyKind GetKind()
    {
      var type = Property!.PropertyType;

      if (Property.Attributes.OfType<PasswordPropertyTextAttribute>().Any(attribute => attribute.Password)) return PropertyKind.Password;
      if (type == typeof(bool)) return PropertyKind.Check;
      if (type == typeof(System.Drawing.Color)) return PropertyKind.Color;
      if (type.IsEnum && type.IsDefined(typeof(FlagsAttribute), false)) return PropertyKind.Flags;
      if (type != typeof(string) && typeof(IList).IsAssignableFrom(type)) return PropertyKind.Collection;
      if (Property.Converter.GetPropertiesSupported() && Value != null) return PropertyKind.Group;
      if (Property.Converter.GetStandardValuesSupported()) return PropertyKind.Choice;
      return PropertyKind.Text;
    }

    public override string ToString() => Name;




    //----------------------------------------------------------------------------------------------
    //                                        value
    //----------------------------------------------------------------------------------------------
    public object? Value => Property?.GetValue(Owner);
    public Type PropertyType => Property!.PropertyType;
    public bool IsReadOnly => Property?.IsReadOnly == true;

    public string Text => Kind switch
    {
      PropertyKind.Category or PropertyKind.Group => "",
      PropertyKind.Password => string.IsNullOrEmpty(Value as string) ? "" : "\u25CF\u25CF\u25CF\u25CF\u25CF\u25CF\u25CF\u25CF",
      PropertyKind.Collection => string.Join(", ", (Value as IList ?? Array.Empty<object>()).Cast<object>()),
      _ => ValueToText(Value)
    };

    public bool IsChecked => Value is true;
    public Brush? Swatch => Value is System.Drawing.Color color ? WpfBrushes.Create(color) : null;

    // shown in bold
    public bool IsModified => Property != null && Kind != PropertyKind.Group && Property.ShouldSerializeValue(Owner!);
    public bool CanReset => Property?.CanResetValue(Owner!) == true;

    private string ValueToText(object? value)
    {
      // some converters have a text for a missing value, such as <please select>
      return Property!.Converter.ConvertToString(null, CultureInfo.CurrentCulture, value) ?? "";
    }

    // throws an exception if the text is not valid
    public object? TextToValue(string text) => Property!.Converter.ConvertFromString(null, CultureInfo.CurrentCulture, text);

    public void SetValue(object? value) => Property!.SetValue(Owner, value);
    public void ResetValue() => Property!.ResetValue(Owner!);

    // show the current value, and also the values of the child rows
    public void Refresh()
    {
      if (Kind == PropertyKind.Choice && !AreChoicesLoaded)
      {
        choices = null;
        Notify(nameof(Choices));
      }

      foreach (string name in new[] { nameof(Text), nameof(IsChecked), nameof(Swatch), nameof(SelectedChoice), nameof(IsModified) }) Notify(name);
      foreach (var row in Children) row.Refresh();
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new(name));




    //----------------------------------------------------------------------------------------------
    //                                       choices
    //----------------------------------------------------------------------------------------------
    // only the current value until LoadChoices is called, because it may take time to list e.g. the audio devices
    public IReadOnlyList<PropertyChoice> Choices => choices ??= [new(Value, Text)];

    public PropertyChoice? SelectedChoice => Choices.FirstOrDefault(choice => Equals(choice.Value, Value));

    public void LoadChoices()
    {
      if (AreChoicesLoaded) return;

      AreChoicesLoaded = true;
      choices = Property!.Converter.GetStandardValues()!.Cast<object?>().Select(value => new PropertyChoice(value, ValueToText(value))).ToArray();
      Notify(nameof(Choices));
      Notify(nameof(SelectedChoice));
    }
  }
}
