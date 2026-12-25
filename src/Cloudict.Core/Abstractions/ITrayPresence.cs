using System;
using System.Collections.Generic;

namespace Cloudict.Abstractions
{
    /// <summary>
    /// A tray/menu-bar presence owned by the platform layer.
    ///
    /// <para>This exists because of a Windows constraint rather than a design preference: Windows
    /// only shows a balloon notification on behalf of a registered tray icon, so whatever shows
    /// notifications there must also own the icon. Having the UI create a second one is what
    /// produced the stray blue "i" icon in 2.x.</para>
    ///
    /// <para>Platforms that do not need this return null from
    /// <see cref="IPlatformServices.TrayPresence"/>, and the application falls back to the
    /// cross-platform tray icon its UI framework provides.</para>
    /// </summary>
    public interface ITrayPresence
    {
        /// <summary>Raised when the user clicks the icon and expects the window back.</summary>
        event EventHandler Activated;

        /// <summary>Sets the hover text, e.g. to reflect whether dictation is running.</summary>
        void SetTooltip(string text);

        /// <summary>
        /// What a right-click on the icon offers. Asked for each time the menu opens, so it shows the
        /// state of that moment. The items are invoked on a background thread.
        /// </summary>
        /// <param name="items">The entries, top to bottom; null stands for a separator. The first is
        /// what a click on the icon does.</param>
        /// <param name="rightToLeft">Lay the menu out for a right-to-left language.</param>
        void SetMenu(Func<IReadOnlyList<TrayMenuItem>> items, bool rightToLeft);
    }

    /// <summary>One entry of the tray icon's menu.</summary>
    public sealed record TrayMenuItem(string Text, Action Invoke);
}
