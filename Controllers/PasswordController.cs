// // PasswordController.cs : CustomizablePWGenerator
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

#region

using CustomizablePWGenerator.Models;
using Microsoft.AspNetCore.Mvc;

#endregion

namespace CustomizablePWGenerator.Controllers;

[Route("api/[controller]")]
[ApiController]
public class PasswordController : ControllerBase
{
    private readonly Password generator = new();

    [Route("getPassword")]
    [HttpGet]
    public Password GetPassword(string template)
    {
        generator.TemplateText = template;
        generator.GeneratePassword();
        return generator;
    }
}