// SPDX-License-Identifier: GPL-3.0-only
// Projetos WPF não incluem System.IO nos usings implícitos (colide com System.Windows.Shapes.Path).
global using System.IO;
global using Path = System.IO.Path;
