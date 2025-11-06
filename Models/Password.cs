// // Password.cs : CustomizablePWGenerator
// // Copyright (C) 2025  Ethan Hann
// //
// // This program is free software: you can redistribute it and/or modify
// // it under the terms of the GNU General Public License as published by
// // the Free Software Foundation, either version 3 of the License, or
// // (at your option) any later version.
// //
// // This program is distributed in the hope that it will be useful,
// // but WITHOUT ANY WARRANTY; without even the implied warranty of
// // MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// // GNU General Public License for more details.
// //
// // You should have received a copy of the GNU General Public License
// // along with this program.  If not, see <https://www.gnu.org/licenses/>.

namespace CustomizablePWGenerator.Models;

public class Password
{
    /// <summary>
    ///     The template text that defines this password.
    /// </summary>
    public string TemplateText { get; set; } = string.Empty;

    ///// <summary>
    ///// The regular expression that defines this password output.
    ///// </summary>
    //public string Regex { get; set; } = string.Empty;

    public string GeneratedPassword { get; set; } = string.Empty;

    //public Parser Parser { get; set; }


    /// <summary>
    ///     Generates a password based on <see cref="TemplateText" />.
    /// </summary>
    /// <returns>An instance of the generated password.</returns>
    public void GeneratePassword()
    {
        Parser p = new(TemplateText);
        GeneratedPassword = p.Pw;
    }
}