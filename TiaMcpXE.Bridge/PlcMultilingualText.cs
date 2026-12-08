// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Plain-text access to Openness <c>MultilingualText</c> (block/type Title and Comment, PlcTag Comment):
    /// <c>Items</c> → <c>MultilingualTextItem.Language.Culture</c> / <c>Text</c>. Unlike the WinCC Unified helpers it
    /// never wraps text in HMI markup. Reflection based, so it also works on test fakes.
    /// </summary>
    internal static class PlcMultilingualText
    {
        /// <summary>Culture name → text for every item (empty texts included).</summary>
        public static Dictionary<string, string> Read(object multilingualText)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Items(multilingualText))
            {
                var culture = CultureOf(item);
                if (culture != null)
                {
                    result[culture] = TextOf(item) ?? string.Empty;
                }
            }

            return result;
        }

        /// <summary>
        /// Sets the text of the item for <paramref name="culture"/>; returns false when the language has no item
        /// (the language is not a project language).
        /// </summary>
        public static bool TrySet(object multilingualText, string culture, string text, out string oldText)
        {
            oldText = null;
            foreach (var item in Items(multilingualText))
            {
                if (!string.Equals(CultureOf(item), culture, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                oldText = TextOf(item) ?? string.Empty;
                var property = item.GetType().GetProperty("Text", BindingFlags.Instance | BindingFlags.Public);
                if (property == null || !property.CanWrite)
                {
                    throw new InvalidOperationException("MultilingualTextItem.Text is not writable.");
                }

                property.SetValue(item, text ?? string.Empty, null);
                return true;
            }

            return false;
        }

        /// <summary>Editing language of the project (LanguageSettings.EditingLanguage.Culture), e.g. de-DE.</summary>
        public static string EditingCulture(object project)
        {
            var settings = TiaOpennessDeviceOperations.GetPropertyValue(project, "LanguageSettings");
            var language = TiaOpennessDeviceOperations.GetPropertyValue(settings, "EditingLanguage");
            return CultureOfLanguage(language);
        }

        private static IEnumerable<object> Items(object multilingualText)
        {
            if (TiaOpennessDeviceOperations.GetPropertyValue(multilingualText, "Items") is IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item != null)
                    {
                        yield return item;
                    }
                }
            }
        }

        private static string CultureOf(object item)
        {
            return CultureOfLanguage(TiaOpennessDeviceOperations.GetPropertyValue(item, "Language"));
        }

        private static string CultureOfLanguage(object language)
        {
            var culture = TiaOpennessDeviceOperations.GetPropertyValue(language, "Culture");
            return culture is CultureInfo info ? info.Name : culture?.ToString();
        }

        private static string TextOf(object item)
        {
            return TiaOpennessDeviceOperations.GetPropertyValue(item, "Text") as string;
        }
    }
}
