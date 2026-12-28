using System;

namespace SkyCD.Presentation.Toolbars;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class ToolbarCategoryAttribute(string titleKey) : Attribute
{
    internal string TitleKey => titleKey;
}
