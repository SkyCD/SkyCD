using System;

namespace SkyCD.Presentation.Toolbars;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class ToolbarCategoryAttribute(string titleKey, int order) : Attribute
{
    internal int Order => order;
    internal string TitleKey => titleKey;
}
