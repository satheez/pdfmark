// WPF projects leave System.IO out of the implicit usings, because Path clashes with System.Windows.Shapes.Path.
global using System.IO;
global using Path = System.IO.Path;
