using System.Runtime.InteropServices;

// As bibliotecas do Windows são carregadas só de System32: uma DLL de mesmo nome ao lado do programa é ignorada.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
