namespace Apps.Contentstack.Models.Entities;

public class LocaleEntity
{
    public string Code { get; set; }
    
    public string Name { get; set; }

    public string? FallbackLocale { get; set; }
}