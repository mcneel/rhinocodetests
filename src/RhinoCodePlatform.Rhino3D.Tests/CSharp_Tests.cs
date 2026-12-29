using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;

using NUnit.Framework;
using TestCaseAttribute = NUnit.Framework.TestCaseAttribute;
using NUnit.Framework.Internal;

using Rhino;
using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Environments;
using Rhino.Runtime.Code.Execution;
using Rhino.Runtime.Code.Execution.Debugging;
using Rhino.Runtime.Code.Execution.Profiling;
using Rhino.Runtime.Code.Diagnostics;
using Rhino.Runtime.Code.Languages;
using Rhino.Runtime.Code.Platform;
using Rhino.Runtime.Code.Testing;
using Rhino.Runtime.Code.Text;
using System.Text.RegularExpressions;

using RhinoCodePlatform.GH.Context;
using RhinoCodePlatform.Rhino3D.Languages.GH1;
using Mono.Cecil;

namespace RhinoCodePlatform.Rhino3D.Tests
{
    [TestFixture]
    public class CSharp_Tests : ScriptFixture
    {
        [Test, TestCaseSource(nameof(GetTestScripts))]
        public void TestCSharp_Script(ScriptInfo scriptInfo)
        {
            scriptInfo.TestSkip();

            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(scriptInfo.Uri);

            RunContext ctx = GetRunContext(scriptInfo);

            ctx.AutoApplyParams = true;
            ctx.OutputStream = GetOutputStream();
            ctx.Outputs["result"] = default;

            if (TryRunCode(scriptInfo, code, ctx, out string errorMessage))
            {
                Assert.True(ctx.Outputs.TryGet("result", out bool data));
                Assert.True(data);
            }
            else
                scriptInfo.AssertError(errorMessage);
        }

        [Test]
        public void TestCSharp_CompileErrorLine_MissingFunction()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;

DoOtherStuff();

void DoStuff(int s)
{
    // try
    // {
    var k;



    var z = Joe.One;
}
");

            var ctx = new BuildContext();

            try
            {
                code.Build(ctx);
            }
            catch (CompileException ex)
            {
                if (ex.Diagnosis.First().Reference.Position.LineNumber != 4)
                    throw;
            }
        }

        [Test]
        public void TestCSharp_Compile_Script()
        {
            // assert throws compile exception on run/debug/profile
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;

a = x + y;
b = new Sphere(Point3d.Origin, x);
");


            code.DebugControls = new DebugContinueAllControls();
            code.Profiler = EmptyProfiler.Default;

            ExecuteException run = Assert.Throws<ExecuteException>(() => code.Run(new RunContext()));
            Assert.IsInstanceOf(typeof(CompileException), run.InnerException);

            ExecuteException debug = Assert.Throws<ExecuteException>(() => code.Debug(new DebugContext()));
            Assert.IsInstanceOf(typeof(CompileException), debug.InnerException);

            ExecuteException profile = Assert.Throws<ExecuteException>(() => code.Profile(new ProfileContext()));
            Assert.IsInstanceOf(typeof(CompileException), profile.InnerException);
        }

        [Test]
        public void TestCSharp_RuntimeErrorLine_InScript()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;

int a = 1 + 2;
int zero = 0;
a = 5 / zero;
");

            RunContext ctx = GetRunContext();

            try
            {
                code.Run(ctx);
            }
            catch (ExecuteException ex)
            {
                if (ex.Position.LineNumber != 6)
                    throw;
            }
        }

        [Test]
        public void TestCSharp_RuntimeErrorLine_InFunction()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;

DoOtherStuff();

void DoStuff(int s)
{
    // try
    // {
    var k = 12;



    var z = Joe.One;
    var y = new Jose();
    var m = new Uri(""file:///"");
    var n = new Jack();
    
    
    var f = 12 / s;

    // Console.WriteLine(12 / s);
    // }
    // catch (Exception ex)
    // {
    //     Console.WriteLine(ex);
    // }
}

void DoOtherStuff() { DoStuff(0); }

enum Joe {
    One,
    Two,
}

class Jack { }

struct Jose { }

");

            RunContext ctx = GetRunContext();

            try
            {
                code.Run(ctx);
            }
            catch (ExecuteException ex)
            {
                if (ex.Position.LineNumber != 20)
                    throw;
            }
        }

        [Test]
        public void TestCSharp_Runtime_NULL_Input()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
a = x is null;
");

            RunContext ctx = GetRunContext();
            ctx.Inputs.Set("x", null);
            ctx.Outputs.Set("a", false);

            code.Run(ctx);

            bool isnull = ctx.Outputs.Get<bool>("a");
            Assert.IsTrue(isnull);
        }

        [Test]
        public void TestCSharp_DebugStop()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
Console.WriteLine(); // line 3
");

            // create debug controls to capture exception on line 9
            // note that a breakpoint on the line must be added. the controls
            // will stepOver the line to capture the exception event.
            var breakpoint = new CodeReferenceBreakpoint(code, 3);
            var controls = new DebugStopperControls(breakpoint);

            var ctx = new DebugContext();

            code.DebugControls = controls;


            Assert.Throws<DebugStopException>(() => code.Debug(ctx));
        }

        [Test]
        public void TestCSharp_DebugPauses_Script()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;
using Rhino.Geometry;

Console.WriteLine(""RunScript"");
a = x + y; // line 7

var sphere = new Sphere(Point3d.Origin, x);
b = (int)sphere.Radius;
");

            var breakpoint = new CodeReferenceBreakpoint(code, 7);
            var controls = new DebugPauseDetectControls(breakpoint);

            using var swallow = new SwallowOutputsStream();
            code.DebugControls = controls;
            code.Debug(new DebugContext
            {
                AutoApplyParams = true,
                OutputStream = swallow,
                Inputs =
                {
                    ["x"] = 21,
                    ["y"] = 21,
                },
                Outputs =
                {
                    ["a"] = 0,
                    ["b"] = 0,
                }
            });

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugPauses_ScriptInstance()
        {
            const string INSTANCE = "__instance__";

            // detect missing variables in global scope does not break debugging.
            // this could happen if roslyn trace-injector does not produce valid code
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
$@"
using System;
using Rhino;

public class Script_Instance
{{
  public void RunScript(double x, double y, ref object a)
  {{
    a = x + y; // line 9
  }}
}}

{INSTANCE} = new Script_Instance();
");

            using DebugContext instctx = new() { AutoApplyParams = true, Outputs = { [INSTANCE] = default } };
            code.Run(instctx);
            dynamic instance = instctx.Outputs.Get(INSTANCE);

            var breakpoint = new CodeReferenceBreakpoint(code, 9);
            var controls = new DebugPauseDetectControls(breakpoint);
            code.DebugControls = controls;

            using (DebugContext ctx = new())
            {
                using DebugGroup g = code.DebugWith(ctx);
                object a = default;
                instance.RunScript(21, 21, ref a);
            }

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugVars_Script()
        {
            // detect auto-declare code params are in global scope.
            // this could happen if roslyn trace-injector does not produce valid code
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;

a = x + y; // line 5
");

            var breakpoint = new CodeReferenceBreakpoint(code, 5);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("x", 21),
                new("y", 21),
            });

            code.DebugControls = controls;
            var ctx = new DebugContext
            {
                AutoApplyParams = true,
                Inputs =
                {
                    ["x"] = 21,
                    ["y"] = 21,
                },
                Outputs =
                {
                    ["a"] = 0,
                }
            };
            code.Debug(ctx);

            Assert.True(controls.Pass);
            Assert.AreEqual(42, ctx.Outputs.Get<int>("a"));
        }

        [Test]
        public void TestCSharp_DebugVars_ScriptInstance()
        {
            // detect missing variables in global scope does not break debugging.
            // this could happen if roslyn trace-injector does not produce valid code
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;

Console.WriteLine(""Test""); // line 5

public class Script_Instance
{
  public void RunScript(double x, double y, ref object a)
  {
    a = x + y;
  }
}
");

            code.Inputs.Add(new Param("x") { AutoDeclare = false });
            code.Inputs.Add(new Param("y") { AutoDeclare = false });

            var breakpoint = new CodeReferenceBreakpoint(code, 5);
            var controls = new DebugVerifyEmptyVarsControls(breakpoint);

            using var swallow = new SwallowOutputsStream();
            code.DebugControls = controls;
            code.Debug(new DebugContext() { OutputStream = swallow });

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugVars_GH1ScriptInstance_RunScriptParams()
        {
            // detect RunScript parameters are visible when debugging.
            // this could happen if roslyn trace-injector filters out method parameters
            Code code = new Grasshopper1Script(@"// #! csharp
using System;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int x, int y, ref object a)
    {
        a = x + y; // line 9
    }
}
").CreateCode();

            AssertRunScriptParams(code, 9);
        }

        [Test]
        public void TestCSharp_DebugVars_GH2ScriptInstance_RunScriptParams()
        {
            // detect RunScript parameters are visible when debugging.
            // this could happen if roslyn trace-injector filters out method parameters
            Code code = Grasshopper2_Tests_Utils.CreateCode(@"// #! csharp
using System;
using Grasshopper2.Components;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int x, int y, ref object a)
    {
        a = x + y; // line 9
    }
}
");

            AssertRunScriptParams(code, 9);
        }

        static void AssertRunScriptParams(Code code, int line)
        {
            var expected = new Dictionary<string, object>();
            var controls = new DebugVerifyVarsControls(new CodeReferenceBreakpoint(code, line), new ExpectedVariable[] { new("this"), new("x"), new("y"), new("a") })
            {
                OnReceivedExpected = s =>
                {
                    expected[s.Id.Identifier] = s.TryGetValue(out object value) ? value : default;
                    return true;
                }
            };
            code.DebugControls = controls;

            // run once so the script creates its instance, then debug RunScript on it the way grasshopper does
            var ctx = new DebugContext { Outputs = { [ScriptRunGroup.SCRIPTINSTANCE_VAR] = default } };
            code.Debug(ctx);
            object instance = ctx.Outputs.Get(ScriptRunGroup.SCRIPTINSTANCE_VAR);
            MethodInfo runScript = instance.GetType().GetMethod("RunScript", BindingFlags.Instance | BindingFlags.NonPublic);

            using DebugGroup g = code.DebugWith(new DebugContext());
            runScript.Invoke(instance, new object[] { 21, 21, null });

            Assert.True(controls.Pass);
            Assert.AreEqual(expected.Count, 4);
            Assert.True(expected.TryGetValue("x", out object x));
            Assert.AreEqual(21, x);
            Assert.True(expected.TryGetValue("y", out object y));
            Assert.AreEqual(21, y);
        }

        [Test]
        public void TestCSharp_DebugPauses_Script_StepOver()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
void First()
{
    Pass(); // line 6
    Pass(); // line 7
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 6), DebugAction.StepOver);
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 7));

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugPauses_Script_StepOut()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
void First()
{
    Pass(); // line 6
    Pass(); // line 7
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 6), DebugAction.StepOut);
            controls.DoNotExpectPause(new CodeReferenceBreakpoint(code, 7));

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugPauses_Script_DoNotStepIn()
        {
            // detect auto-declare code params are in global scope.
            // this could happen if roslyn trace-injector does not produce valid code
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
void First()
{
    Pass(); // line 6
    Pass();
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 6), DebugAction.StepIn);
            controls.DoNotExpectPause(new CodeReferenceBreakpoint(code, 3));

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugReturn_Script()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
int Second()
{
    Pass(); // line 6
    return 12; // line 7
}
void First()
{
    Second();
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 6), DebugAction.StepOver);
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 7));

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugNested_Script()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
void Second() {}
void First()
{
    Pass(); // line 7
    Second(); // line 8
    Pass();
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 7), DebugAction.StepOver);
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 8), DebugAction.Continue);

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugNestedNested_Script()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
int Second()
{
    Pass(); // line 6
    Pass();
    Pass();
    return 12;
}
void First()
{
    Pass();
    Second(); // line 14
    Pass();
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 14), DebugAction.StepIn);
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 6), DebugAction.Continue);

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert()
        {
            var script = new Grasshopper1Script(@"
// #! csharp
// Grasshopper Script
using System;
a = ""Hello Python 3 in Grasshopper!"";
Console.WriteLine(a);
");

            script.ConvertToScriptInstance(addSolve: false, addPreview: false);

            // NOTE:
            // no params are defined so RunScript() is empty
            // FIXME:
            // comments are removed in C# conversion
            Assert.AreEqual(@"
// #! csharp
// Grasshopper Script
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;
using Rhino.Collections;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
  /* 
    Members:
      RhinoDoc RhinoDocument
      GH_Document GrasshopperDocument
      IGH_Component Component
      int Iteration

    Methods (Virtual & overridable):
      Print(string text)
      Print(string format, params object[] args)
      Reflect(object obj)
      Reflect(object obj, string method_name)
  */

  private void RunScript()
  {
    a = ""Hello Python 3 in Grasshopper!"";
    Console.WriteLine(a);
  }
}

", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_LastEmptyLine()
        {
            var script = new Grasshopper1Script(@"
// #! csharp
// Grasshopper Script
using System;
a = ""Hello Python 3 in Grasshopper!"";
Console.WriteLine(a);");

            script.ConvertToScriptInstance(addSolve: false, addPreview: false);

            // NOTE:
            // no params are defined so RunScript() is empty
            Assert.AreEqual(@"
// #! csharp
// Grasshopper Script
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;
using Rhino.Collections;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
  /* 
    Members:
      RhinoDoc RhinoDocument
      GH_Document GrasshopperDocument
      IGH_Component Component
      int Iteration

    Methods (Virtual & overridable):
      Print(string text)
      Print(string format, params object[] args)
      Reflect(object obj)
      Reflect(object obj, string method_name)
  */

  private void RunScript()
  {
    a = ""Hello Python 3 in Grasshopper!"";
    Console.WriteLine(a);  }
}

", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_WithFunction()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-82125
            var script = new Grasshopper1Script(@"
// #! csharp
// Grasshopper Script
using System;
a = ""Hello Python 3 in Grasshopper!"";
Console.WriteLine(a);

int Test()
{
    return 42;
}
");

            script.ConvertToScriptInstance(addSolve: false, addPreview: false);

            // NOTE:
            // no params are defined so RunScript() is empty
            Assert.AreEqual(@"
// #! csharp
// Grasshopper Script
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;
using Rhino.Collections;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
  /* 
    Members:
      RhinoDoc RhinoDocument
      GH_Document GrasshopperDocument
      IGH_Component Component
      int Iteration

    Methods (Virtual & overridable):
      Print(string text)
      Print(string format, params object[] args)
      Reflect(object obj)
      Reflect(object obj, string method_name)
  */

  private void RunScript()
  {
    a = ""Hello Python 3 in Grasshopper!"";
    Console.WriteLine(a);
  }

  private int Test()
  {
    return 42;
  }
}

", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_WithFunctionWithParams()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-82125
            var script = new Grasshopper1Script(@"
// #! csharp
// Grasshopper Script
using System;
a = ""Hello Python 3 in Grasshopper!"";
Console.WriteLine(a);

int Test(int x, int y)
{
    return 42;
}
");

            script.ConvertToScriptInstance(addSolve: false, addPreview: false);

            // NOTE:
            // no params are defined so RunScript() is empty
            Assert.AreEqual(@"
// #! csharp
// Grasshopper Script
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;
using Rhino.Collections;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
  /* 
    Members:
      RhinoDoc RhinoDocument
      GH_Document GrasshopperDocument
      IGH_Component Component
      int Iteration

    Methods (Virtual & overridable):
      Print(string text)
      Print(string format, params object[] args)
      Reflect(object obj)
      Reflect(object obj, string method_name)
  */

  private void RunScript()
  {
    a = ""Hello Python 3 in Grasshopper!"";
    Console.WriteLine(a);
  }

  private int Test(int x, int y)
  {
    return 42;
  }
}

", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_AddSolveOverrides()
        {
            var script = new Grasshopper1Script(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }
}
");

            script.ConvertToScriptInstance(addSolve: true, addPreview: false);

            Assert.AreEqual(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }

    public override void BeforeRunScript()
    {
    }

    public override void AfterRunScript()
    {
    }
}
", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_AddPreviewOverrides()
        {
            var script = new Grasshopper1Script(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }
}
");

            script.ConvertToScriptInstance(addSolve: false, addPreview: true);

            Assert.AreEqual(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }

    public override BoundingBox ClippingBox => BoundingBox.Empty;

    public override void DrawViewportMeshes(IGH_PreviewArgs args)
    {
    }

    public override void DrawViewportWires(IGH_PreviewArgs args)
    {
    }
}
", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_AddBothOverrides()
        {
            var script = new Grasshopper1Script(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }
}
");

            script.ConvertToScriptInstance(addSolve: true, addPreview: true);

            Assert.AreEqual(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }

    public override void BeforeRunScript()
    {
    }

    public override void AfterRunScript()
    {
    }

    public override BoundingBox ClippingBox => BoundingBox.Empty;

    public override void DrawViewportMeshes(IGH_PreviewArgs args)
    {
    }

    public override void DrawViewportWires(IGH_PreviewArgs args)
    {
    }
}
", script.Text);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Convert_AddBothOverrides_Steps()
        {
            var script = new Grasshopper1Script(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }
}
");

            script.ConvertToScriptInstance(addSolve: true, addPreview: false);
            script.ConvertToScriptInstance(addSolve: false, addPreview: true);

            Assert.AreEqual(@"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }

    public override void BeforeRunScript()
    {
    }

    public override void AfterRunScript()
    {
    }

    public override BoundingBox ClippingBox => BoundingBox.Empty;

    public override void DrawViewportMeshes(IGH_PreviewArgs args)
    {
    }

    public override void DrawViewportWires(IGH_PreviewArgs args)
    {
    }
}
", script.Text);
        }

        [Test]
        public void TestCSharp_Library()
        {
            ILanguage csharp = GetLanguage(LanguageSpec.CSharp);

            TryGetTestFilesPath(out string fileDir);
            ILanguageLibrary library = csharp.CreateLibrary(new Uri(Path.Combine(fileDir, "cs", "test_library")));

            Assert.True(library.GetCodes().All(c => LanguageSpec.CSharp.Matches(c.LanguageSpec)));
        }

        [Test]
        public void TestCSharp_DebugDisconnects()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83214
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Test(int v) { value = v; return; }
void First()
{
    Test(0);  // line 6
    Test(42); // line 7
}

First();
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 6), DebugAction.Disconnect);
            controls.DoNotExpectPause(new CodeReferenceBreakpoint(code, 7));

            var ctx = new DebugContext
            {
                AutoApplyParams = true,
                Outputs = { ["value"] = default }
            };
            code.DebugControls = controls;
            code.Debug(ctx);

            Assert.True(controls.Pass);
            Assert.IsTrue(ctx.Outputs.Get<int>("value") == 42);
        }

        [Test]
        public void TestCSharp_DebugTracer_VoidLambda()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83216
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
int value = 0;

void Test(int v) => value = v;

Test(42);
");

            code.DebugControls = new DebugContinueAllControls();
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_TextFlagLookup()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
$@"
// flag: grasshopper.inputs.marshaller.asStructs
using System;
");

            var ctx = new RunContext();
            code.Run(ctx);

            Assert.IsTrue(ctx.Options.Get("grasshopper.inputs.marshaller.asStructs", false));
        }

        [Test]
        public void TestCSharp_AwaitPass()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// async: true
using System;
using System.Threading;
using System.Threading.Tasks;
 
async Task<int> Compute()
{
    await Task.Delay(TimeSpan.FromMilliseconds(2000));
    return 42;
}
 
int result = await Compute();
");

            Assert.DoesNotThrow(() => code.Build(new BuildContext()));
        }

        [Test]
        public void TestCSharp_AwaitPass_IfStatement()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// async: true
using System;
using System.Threading;
using System.Threading.Tasks;
 
async Task<bool> Compute()
{
    await Task.Delay(TimeSpan.FromMilliseconds(2000));
    return true;
}
 
if (await Compute()) { }
");

            Assert.DoesNotThrow(() => code.Build(new BuildContext()));
        }

        [Test]
        public void TestCSharp_AwaitFail()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Threading;
using System.Threading.Tasks;
 
async Task<int> Compute()
{
    await Task.Delay(TimeSpan.FromMilliseconds(2000));
    return 42;
}
 
int result = await Compute();
");

            CompileException ex = Assert.Throws<CompileException>(() => code.Build(new BuildContext()));

            Assert.AreEqual(1, ex.Diagnosis.Length);

            Diagnostic d = ex.Diagnosis.First();
            Assert.AreEqual(DiagnosticSeverity.Error, d.Severity);
            Assert.AreEqual("The 'await' operator can only be used within an async method. Consider marking this method with the 'async' modifier and changing its return type to 'Task'.", d.Message);
        }

        [Test]
        public void TestCSharp_AwaitFail_IfStatement()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Threading;
using System.Threading.Tasks;
 
async Task<bool> Compute()
{
    await Task.Delay(TimeSpan.FromMilliseconds(2000));
    return true;
}
 
if (await Compute()) { }
");

            CompileException ex = Assert.Throws<CompileException>(() => code.Build(new BuildContext()));

            Assert.AreEqual(1, ex.Diagnosis.Length);

            Diagnostic d = ex.Diagnosis.First();
            Assert.AreEqual(DiagnosticSeverity.Error, d.Severity);
            Assert.AreEqual("The 'await' operator can only be used within an async method. Consider marking this method with the 'async' modifier and changing its return type to 'Task'.", d.Message);
        }

        [Test]
        public void TestCSharp_Threaded_ExclusiveStreams()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode("using System;Console.WriteLine($\"{a} {b}\");");

            string[] outputs = RunManyExclusiveStreams(code, 3);

            Assert.AreEqual($"21 21{Environment.NewLine}", outputs[0]);
            Assert.AreEqual($"22 22{Environment.NewLine}", outputs[1]);
            Assert.AreEqual($"23 23{Environment.NewLine}", outputs[2]);
        }

        [Test]
        public void TestCSharp_Threaded_ExclusiveStreams_NestedFunction()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(@"
using System;

void testConsole()
{
    Console.WriteLine($""{a} {b}"");
}

testConsole();
");

            string[] outputs = RunManyExclusiveStreams(code, 3);

            Assert.AreEqual($"21 21{Environment.NewLine}", outputs[0]);
            Assert.AreEqual($"22 22{Environment.NewLine}", outputs[1]);
            Assert.AreEqual($"23 23{Environment.NewLine}", outputs[2]);
        }

        [Test]
        public void TestCSharp_Threaded_ExclusiveStreams_StaticFunction()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(@"
using System;

Test.TestConsole(a, b);

static class Test {
public static void TestConsole(int a, int b)
{
    Console.WriteLine($""{a} {b}"");
}}
");

            string[] outputs = RunManyExclusiveStreams(code, 3);

            Assert.AreEqual(string.Empty, outputs[0]);
            Assert.AreEqual(string.Empty, outputs[1]);
            Assert.AreEqual(string.Empty, outputs[2]);
        }

        [Test]
        public void TestCSharp_DebugReturn_FromCtor()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
class F {
    public F()
    {
        Pass();
    }
    public void Pass() { }
    public void Show() { }
}
var f = new F();    // line 11
f.Show();           // line 12
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 11), DebugAction.StepOver);
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 12));

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugIf_Scope()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
if (int.TryParse(""12"", out int res))
    Pass();             // line 5
");

            var breakpoint = new CodeReferenceBreakpoint(code, 5);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("test", 12),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugIfElse_Scope()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
object v = ""t"";
if (v is int test)
    Pass();
// trace calls in else clause should not 'res'
else
    Pass();
");

            var controls = new DebugPauseDetectControls();
            code.DebugControls = controls;

            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugIfElse_Scope_Out_If()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
if (int.TryParse(""12"", out int res))
    Pass();             // line 5
// trace calls in else clause should report 'res'
else
    Pass();              // line 8
");

            var breakpoint = new CodeReferenceBreakpoint(code, 5);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("res", 12),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugIfElse_Scope_Out_Else()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
if (int.TryParse(""-"", out int res))
    Pass();             // line 5
// trace calls in else clause should report 'res'
else
    Pass();              // line 8
");

            var breakpoint = new CodeReferenceBreakpoint(code, 8);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("res", 0),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugIfElse_Scope_Is_If()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
object v = 12;
if (v is int test)
    Pass();     // line 6
// trace calls in else clause should not 'res'
else
    Pass();
");

            var breakpoint = new CodeReferenceBreakpoint(code, 6);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("test", 12),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugIfElse_Scope_Is_Else()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void Pass() {}
object v = ""-"";
if (v is int test)
    Pass();
// trace calls in else clause should not 'res'
else
    Pass();     // line 9
");

            var breakpoint = new CodeReferenceBreakpoint(code, 9);
            var controls = new DebugVerifyVarsControls(breakpoint, new UnexpectedVariable[]
            {
                new("test"),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugSwitch_Scope()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83950
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
int test = 12;
switch (test)
{
    case 10:
        int m = 42;
        Console.WriteLine(m);
        break;
    case 12:
        Console.WriteLine(""'m' should not be here"");
        break;
}
");

            var controls = new DebugPauseDetectControls();
            code.DebugControls = controls;

            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugSwitch_Scope_Expected()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83950
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
int test = 10;
switch (test)
{
    case 10:
        int m = 42;
        Console.WriteLine(m); // line 8
        break;
    case 12:
        Console.WriteLine(""'m' should not be here"");
        break;
}
");

            var breakpoint = new CodeReferenceBreakpoint(code, 8);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("m", 42),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugSwitch_Scope_NotExpected()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83950
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
int test = 12;
switch (test)
{
    case 10:
        int m = 42;
        Console.WriteLine(m);
        break;
    case 12:
        Console.WriteLine(""'m' should not be here""); // line 11
        break;
}
");

            var breakpoint = new CodeReferenceBreakpoint(code, 11);
            var controls = new DebugVerifyVarsControls(breakpoint, new UnexpectedVariable[]
            {
                new("m"),
            });
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugThis_ClassMethod()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-81598
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
class F {
    public void Test() {
        Console.WriteLine(); // line 5
    }
}
var f = new F();
f.Test();
");

            var breakpoint = new CodeReferenceBreakpoint(code, 5);
            var controls = new DebugVerifyVarsControls(breakpoint, new ExpectedVariable[]
            {
                new("this"),
            });

            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_ExecSpec_Platform_First()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// platform: rhino3d@8
// platform: revit 2023
using System;
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetPlatformSpec(out PlatformSpec pspec));
            Assert.AreEqual(new PlatformSpec("*.*.rhino3d", "8.*.*"), pspec);
        }

        [Test]
        public void TestCSharp_ExecSpec_Platform_FirstValid()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// platform: 
// platform: rhino3d@8
using System;
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetPlatformSpec(out PlatformSpec pspec));
            Assert.AreEqual(new PlatformSpec("*.*.rhino3d", "8.*.*"), pspec);
        }

        [Test]
        public void TestCSharp_ExecSpec_Async_First()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// async: true
// async: false
using System;
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetAsync(out bool isAsync));
            Assert.True(isAsync);
        }

        [Test]
        public void TestCSharp_ExecSpec_Async_FirstValid()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// async: maybe
// async: true
using System;
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetAsync(out bool isAsync));
            Assert.True(isAsync);
        }

        [Test]
        public void TestCSharp_ExecSpec_EnvironId_First()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// venv: first_custom
// venv: second_custom
using System;
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetEnvironId(out string environid));
            Assert.AreEqual("first_custom", environid);
        }

        [Test]
        public void TestCSharp_ExecSpec_EnvironId_FirstValid()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// venv: 
// venv: first_custom
using System;
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetEnvironId(out string environid));
            Assert.AreEqual("first_custom", environid);
        }

        [Test]
        public void TestCSharp_Flags_Defaults()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode();

            ReadOnlyContextOptions cdefautls = code.GetContextOptionsDefaults();
            foreach (string key in cdefautls)
            {
                Assert.False(cdefautls.Get<bool>(key));
            }
        }

        [Test]
        public void TestCSharp_Flags()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
# flag: csharp.compiler.optimize
# flag: csharp.compiler.unsafe
import os
");

            ExecSpecifierResult execSpec = code.Text.GetExecSpecs();

            Assert.True(execSpec.TryGetContextOptions(out ReadOnlyContextOptions opts));
            Assert.True(opts.Get("csharp.compiler.optimize", false));
            Assert.True(opts.Get("csharp.compiler.unsafe", false));
        }

        class CompletionInfoComparer : IComparer<CompletionInfo>
        {
            // '0_' > '1_' > '_zzz' > 'Name' > 'name'
            public int Compare(CompletionInfo x, CompletionInfo y)
            {
                string xs = x.SortText ?? string.Empty;
                string ys = y.SortText ?? string.Empty;

                for (int i = 0; i < xs.Length; i++)
                {
                    if (i >= ys.Length)
                    {
                        break;
                    }

                    char cx = xs[i];
                    char cy = ys[i];

                    bool xisdigit = char.IsDigit(cx);
                    bool yisdigit = char.IsDigit(cy);

                    bool xunder = '_' == cx;
                    bool yunder = '_' == cy;

                    if (xisdigit && yisdigit)
                    {
                        int xint = cx - '0';
                        int yint = cy - '0';
                        int icomp = xint.CompareTo(yint);
                        if (0 == icomp)
                            continue;
                        return icomp;
                    }

                    if (xisdigit)
                        return -1;
                    if (yisdigit)
                        return 1;

                    if (xunder && !yunder)
                        return -1;
                    if (yunder && !xunder)
                        return 1;

                    int ccomp = StringComparer.CurrentCulture.Compare(cx, cy);
                    if (0 == ccomp)
                        continue;
                    return ccomp;
                }

                if (ys.Length > xs.Length)
                    return -1;

                if (ys.Length == xs.Length)
                    return 0;

                return 1;
            }
        }

        static IEnumerable<CompletionInfo> CompleteAtPosition(Code code, int position, CompleteOptions? options = default)
        {
            CompleteOptions opts = options ?? CompleteOptions.Empty;

            code.Language.Support.BeginSupport(code);
            IEnumerable<CompletionInfo> completions = code.Language.Support.Complete(SupportRequest.Empty(), code, position, opts);
            code.Language.Support.EndSupport(code);

            // NOTE:
            // using sortText to order completions to match Monaco behaviour
            return completions.Order(new CompletionInfoComparer());
        }

        // completions as Ctrl+Space asks for them, with nothing held back
        static IEnumerable<CompletionInfo> CompleteExhaustiveAtPosition(Code code, int position)
        {
            SupportRequest request = SupportRequest.Empty();
            request.Options.Set("csharp.completion.exhaustive");

            code.Language.Support.BeginSupport(code);
            IEnumerable<CompletionInfo> completions = code.Language.Support.Complete(request, code, position, CompleteOptions.Empty);
            code.Language.Support.EndSupport(code);

            return completions.Order(new CompletionInfoComparer());
        }

        // NOTE:
        // RH-99778: completion right after a space, '(' or ',' with nothing typed yet.
        // each test below is a case of the RH-99778 manual test, with its number and expected result.
        [Test]
        public void TestCSharp_Complete_NothingTyped_Return()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 1: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

Brep MakeBrep()
{
    return ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Return_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 2: CurveKnotStyle and its values
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

CurveKnotStyle style = CurveKnotStyle.Chord;

CurveKnotStyle Knots()
{
    return ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(7, completions.Length);
            Assert.AreEqual("CurveKnotStyle", completions[0].Text);
            Assert.Contains("CurveKnotStyle.Uniform", names);
            Assert.Contains("CurveKnotStyle.Chord", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRoot", names);
            Assert.Contains("CurveKnotStyle.UniformPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRootPeriodic", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_ReturnNew()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 3: types (before: nothing)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Plane MakePlane()
{
    return new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);
            foreach (CompletionInfo c in completions)
                Assert.IsTrue(c.Kind == CompletionKind.Class || c.Kind == CompletionKind.Struct || c.Kind == CompletionKind.Interface
                           || c.Kind == CompletionKind.Enum || c.Kind == CompletionKind.Module || c.Kind == CompletionKind.TypeParameter, c.Text);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_ReturnNew_Type()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 4: nothing (before: about 120 keywords and functions)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Plane MakePlane()
{
    return new Plane ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Case()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 5: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;

int n = 0;

switch (n)
{
    case ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Case_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 6: CurveKnotStyle and its values
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

CurveKnotStyle style = CurveKnotStyle.Chord;

switch (style)
{
    case ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(7, completions.Length);
            Assert.AreEqual("CurveKnotStyle", completions[0].Text);
            Assert.Contains("CurveKnotStyle.Uniform", names);
            Assert.Contains("CurveKnotStyle.Chord", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRoot", names);
            Assert.Contains("CurveKnotStyle.UniformPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRootPeriodic", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Assignment_Declaration()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 7: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

Brep b2 = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Assignment_Var()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 8: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

var x = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Assignment_Existing()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 9: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;

double tolerance = 0.01;

tolerance = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Arguments_First()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 10: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Arguments_Second()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 11: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_If()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 12: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

if (";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Parenthesis()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 13: nothing (before: everything in scope)
            string s = @"// #! csharp
using System;

double tolerance = 0.01;

var d = (";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Assignment_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 14: CurveKnotStyle and its values
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

CurveKnotStyle style = CurveKnotStyle.Chord;

CurveKnotStyle k = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(7, completions.Length);
            Assert.AreEqual("CurveKnotStyle", completions[0].Text);
            Assert.Contains("CurveKnotStyle.Uniform", names);
            Assert.Contains("CurveKnotStyle.Chord", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRoot", names);
            Assert.Contains("CurveKnotStyle.UniformPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRootPeriodic", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Assignment_Bool()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 15: true, false
            string s = @"// #! csharp
using System;

bool flag = true;

bool on = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(2, completions.Length);
            Assert.Contains("false", names);
            Assert.Contains("true", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Arguments_Bool()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 16: true, false
            string s = @"// #! csharp
using System;

bool flag = true;

void SetFlag(bool on) { }

SetFlag(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(2, completions.Length);
            Assert.Contains("false", names);
            Assert.Contains("true", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Arguments_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 17: CurveKnotStyle and its values
            string s = @"// #! csharp
using System;
using System.Collections.Generic;
using Rhino.Geometry;

CurveKnotStyle style = CurveKnotStyle.Chord;

var c = Curve.CreateInterpolatedCurve(new List<Point3d>(), 3, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(7, completions.Length);
            Assert.AreEqual("CurveKnotStyle", completions[0].Text);
            Assert.Contains("CurveKnotStyle.Uniform", names);
            Assert.Contains("CurveKnotStyle.Chord", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRoot", names);
            Assert.Contains("CurveKnotStyle.UniformPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordPeriodic", names);
            Assert.Contains("CurveKnotStyle.ChordSquareRootPeriodic", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Arguments_Out()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 18: out, out Curve[], true, false
            // ("out Curve[] " ends with a space, ready for the variable name)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;
double tolerance = 0.01;
Curve[] curves = null;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, b, tolerance, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.AreEqual(4, completions.Length);
            Assert.Contains("out", names);
            Assert.Contains("out Curve[] ", names);
            Assert.Contains("false", names);
            Assert.Contains("true", names);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Arguments_OutVariable()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 19: curves
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;
double tolerance = 0.01;
Curve[] curves = null;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, b, tolerance, out ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.AreEqual(1, completions.Length);
            Assert.AreEqual("curves", completions[0].Text);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_New_Declaration()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 20: types, Plane first (unchanged)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Plane p = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);
            Assert.AreEqual("Plane", completions[0].Text);
            foreach (CompletionInfo c in completions)
                Assert.IsTrue(c.Kind == CompletionKind.Class || c.Kind == CompletionKind.Struct || c.Kind == CompletionKind.Interface
                           || c.Kind == CompletionKind.Enum || c.Kind == CompletionKind.Module || c.Kind == CompletionKind.TypeParameter, c.Text);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_New_Argument()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 21: types (before: nothing)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

var c2 = Curve.CreateInterpolatedCurve(new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);
            foreach (CompletionInfo c in completions)
                Assert.IsTrue(c.Kind == CompletionKind.Class || c.Kind == CompletionKind.Struct || c.Kind == CompletionKind.Interface
                           || c.Kind == CompletionKind.Enum || c.Kind == CompletionKind.Module || c.Kind == CompletionKind.TypeParameter, c.Text);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_New_Assignment()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 22: types (before: nothing)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Plane pl = Plane.WorldXY;

pl = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);
            foreach (CompletionInfo c in completions)
                Assert.IsTrue(c.Kind == CompletionKind.Class || c.Kind == CompletionKind.Struct || c.Kind == CompletionKind.Interface
                           || c.Kind == CompletionKind.Enum || c.Kind == CompletionKind.Module || c.Kind == CompletionKind.TypeParameter, c.Text);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_AfterName()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 23: nothing (before: about 120 keywords and functions)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

var y = b ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_If_AfterName()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 24: nothing (before: about 120 keywords and functions)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

if (b ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_AfterValue()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 25: nothing (before: about 120 keywords and functions)
            string s = @"// #! csharp
using System;

double tolerance = 0.01;

tolerance * 2 ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NothingTyped_Members()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99778
            // case 28: the members of Brep (unchanged)
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b = null;

b.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.Greater(completions.Length, 50);
            Assert.Contains("CapPlanarHoles", names);
        }

        static IEnumerable<SignatureInfo> CompleteSignatureAtPosition(Code code, int position, CompleteSignatureOptions? options = default)
        {
            code.Language.Support.BeginSupport(code);
            IEnumerable<SignatureInfo> completions = code.Language.Support.CompleteSignature(SupportRequest.Empty(), code, position, options ?? CompleteSignatureOptions.Empty);
            code.Language.Support.EndSupport(code);
            return completions;
        }

        [Test]
        public void TestCSharp_Compile_Unsafe_Error()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-81598
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;

unsafe
{
    int d = 42;
}
");

            ExecuteException run = Assert.Throws<ExecuteException>(() => code.Run(new RunContext()));
            Assert.IsInstanceOf(typeof(CompileException), run.InnerException);
        }

        [Test]
        public void TestCSharp_Compile_Unsafe()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-81598
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
// flag: csharp.compiler.unsafe
using System;

unsafe
{
    int d = 42;
}
");

            Assert.DoesNotThrow(() => code.Run(new RunContext()));
        }

        [Test]
        public void TestCSharp_Complete_Provider()
        {
            string s = "using System.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains(nameof(System.Reflection), names);
            Assert.Contains(nameof(System.Collections), names);
        }

        [Test]
        public void TestCSharp_Complete_Provider_AfterDiagnose()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-98043
            // Code.TryDiagnose brackets its own Begin/EndSupport on the code.
            // e.g. GH1 script component diagnoses the code when collecting
            // parameters while the editor is open. this must not tear down
            // the support session (workspace and completion provider) held
            // by the open editor on the same code
            string s = "using System.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            // NOTE:
            // not using CompleteAtPosition() here. that helper brackets each
            // Complete call with its own Begin/EndSupport which would recreate
            // the completion provider and mask the regression. this test holds
            // a single long-lived session like an open editor does
            ISupport support = code.Language.Support;
            support.BeginSupport(code);
            try
            {
                Assert.IsNotEmpty(support.Complete(SupportRequest.Empty(), code, s.Length, CompleteOptions.Empty));

                Assert.True(code.TryDiagnose(new DiagnoseOptions { Errors = true }, out IEnumerable<Diagnostic> _));

                Assert.IsNotEmpty(support.Complete(SupportRequest.Empty(), code, s.Length, CompleteOptions.Empty));
            }
            finally
            {
                support.EndSupport(code);
            }
        }

        [Test]
        public void TestCSharp_ScriptInstance_Complete_Self()
        {
            string s = @"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
        this.";
            var script = new Grasshopper1Script(s + @"
    }
}
");

            Code code = script.CreateCode();

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains("Component", names);
            Assert.Contains("GrasshopperDocument", names);
            Assert.Contains("Iteration", names);
            Assert.Contains("RhinoDocument", names);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Complete_SelfRhinoDoc()
        {
            string s = @"// #! csharp
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
        this.RhinoDocument.";
            var script = new Grasshopper1Script(s + @"
    }
}
");

            Code code = script.CreateCode();

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains("ActiveCommandId", names);
            Assert.Contains("Objects", names);
        }

        [Test]
        public void TestCSharp_ScriptInstance_Complete_AssemblyReference()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-72523
            string s = @"// #! csharp
# r ""{0}""
using System;
using Rhino;
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
        zTools.";
            s = s.Replace("{0}", GetTestScript("cs", "zTools.dll").First());
            var script = new Grasshopper1Script(s + @"
    }
}
");

            Code code = script.CreateCode();

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains("CurveFeature", names);
            Assert.Contains("MeshFeature", names);
        }

        [Test]
        public void TestCSharp_CompileGuard_Library()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-84921
            ILanguage csharp = GetLanguage(LanguageSpec.CSharp);

            TryGetTestFilesPath(out string fileDir);
            ILanguageLibrary library = csharp.CreateLibrary(new Uri(Path.Combine(fileDir, "cs", "test_library_compileguard")));

            Assert.IsTrue(library.TryBuild(new LibraryBuildContext(), out CompileReference cred, out Diagnosis _));

            byte[] data = File.ReadAllBytes(cred.Path);
            Assembly a = Assembly.Load(data);

            Type t = a.GetType("Test_Library_CompileGuard.Test");
            dynamic inst = Activator.CreateInstance(t);

            Assert.AreEqual(42, inst.TestLibrary());
        }

        [Test]
        public void TestCSharp_CompileGuard_Library_Not()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-84921
            ILanguage csharp = GetLanguage(LanguageSpec.CSharp);

            TryGetTestFilesPath(out string fileDir);
            ILanguageLibrary library = csharp.CreateLibrary(new Uri(Path.Combine(fileDir, "cs", "test_library_compileguard_not")));

            // NOTE:
            // using BuildOptions does not add LIBRARY compile guard
            var context = new LibraryBuildContext();
            context.CompileGuards.Remove(LibraryBuildOptions.DEFINE_LIBRARY.Identifier);
            Assert.IsTrue(library.TryBuild(context, out CompileReference cred, out Diagnosis _));

            byte[] data = File.ReadAllBytes(cred.Path);
            Assembly a = Assembly.Load(data);

            Type t = a.GetType("Test_Library_CompileGuard_Not.Test");
            dynamic inst = Activator.CreateInstance(t);

            Assert.AreEqual(42, inst.TestNotLibrary());
        }

        [Test]
        public void TestCSharp_Complete_ProjectServerArgs_RhinoCommand()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85037
            string s = @"// #! csharp
using System;
Console.WriteLine(__rhino_command__.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @");
Console.WriteLine(__rhino_doc__);
Console.WriteLine(__rhino_runmode__);
Console.WriteLine(__is_interactive__);
");

            code.Inputs.Set(RhinoCode.ProjectServers.GetArguments(LanguageSpec.CSharp));

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains(nameof(Rhino.Commands.Command.Id), names);
            Assert.Contains(nameof(Rhino.Commands.Command.EnglishName), names);
            Assert.Contains(nameof(Rhino.Commands.Command.LocalName), names);
        }

        [Test]
        public void TestCSharp_Complete_ProjectServerArgs_RhinoDoc()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85037
            string s = @"// #! csharp
using System;
Console.WriteLine(__rhino_command__);
Console.WriteLine(__rhino_doc__.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @");
Console.WriteLine(__rhino_runmode__);
Console.WriteLine(__is_interactive__);
");

            code.Inputs.Set(RhinoCode.ProjectServers.GetArguments(LanguageSpec.CSharp));

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains(nameof(Rhino.RhinoDoc.Bitmaps), names);
            Assert.Contains(nameof(Rhino.RhinoDoc.HatchPatterns), names);
        }

        [Test]
        public void TestCSharp_Complete_ProjectServerArgs_RhinoRunMode()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85037
            string s = @"// #! csharp
using System;
Console.WriteLine(__rhino_command__);
Console.WriteLine(__rhino_doc__);
Console.WriteLine(__rhino_runmode__.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @");
Console.WriteLine(__is_interactive__);
");

            code.Inputs.Set(RhinoCode.ProjectServers.GetArguments(LanguageSpec.CSharp));

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains(nameof(Enum.HasFlag), names);
        }

        [Test]
        public void TestCSharp_Complete_ProjectServerArgs_RhinoRunModeIsInteractive()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85037
            string s = @"// #! csharp
using System;
Console.WriteLine(__rhino_command__);
Console.WriteLine(__rhino_doc__);
Console.WriteLine(__rhino_runmode__);
Console.WriteLine(__is_interactive__.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @");
");

            code.Inputs.Set(RhinoCode.ProjectServers.GetArguments(LanguageSpec.CSharp));

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);
            Assert.Contains(nameof(bool.TryFormat), names);
        }

        [Test]
        public void TestCSharp_Complete_ProjectServerArgs_PositionInUsings()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85098
            string s = @"// #! csharp
using System;
using System.Linq;
using System.Threading;
using System.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
using Rhino;

var lcid = Rhino.ApplicationSettings.AppearanceSettings.LanguageIdentifier;
var culture = System.Globalization.CultureInfo.GetCultureInfo(lcid);

Console.WriteLine(lcid);

Console.WriteLine(culture);
Console.WriteLine(Thread.CurrentThread.CurrentCulture);
Console.WriteLine(Thread.CurrentThread.CurrentUICulture);
");

            code.Inputs.Set(RhinoCode.ProjectServers.GetArguments(LanguageSpec.CSharp));

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains(nameof(System.Threading), names);
            Assert.Contains(nameof(System.Globalization), names);
        }

        [Test]
        public void TestCSharp_CompileGuard_Library_AsCode()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-84921
            ILanguage csharp = GetLanguage(LanguageSpec.CSharp);

            // ensure main.cs is executed including types.cs and
            // without LIBRARY compile guard
            TryGetTestFilesPath(out string fileDir);
            Uri mainFile = new(Path.Combine(fileDir, "cs", "test_library_as_code", "Main.cs"));
            Uri otherFile = new(Path.Combine(fileDir, "cs", "test_library_as_code", "Types.cs"));

            Code code = csharp.CreateCode(mainFile);
            code.Text.References.Add(new SourceCode(otherFile));

            int _add_;
            double _solve_;

            var ctx = new RunContext
            {
                AutoApplyParams = true,
                Outputs =
                {
                    [nameof(_add_)] = 0,
                    [nameof(_solve_)] = 0d,
                }
            };

            Assert.DoesNotThrow(() => code.Run(ctx));

            Assert.IsTrue(ctx.Outputs.TryGet(nameof(_add_), out _add_));
            Assert.AreEqual(52, _add_);

            Assert.IsTrue(ctx.Outputs.TryGet(nameof(_solve_), out _solve_));
            Assert.AreEqual(42, _solve_);
        }

        [Test]
        public void TestCSharp_CompileGuard_Library_AsCode_Debug()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-84921
            ILanguage csharp = GetLanguage(LanguageSpec.CSharp);

            // ensure main.cs is executed including types.cs and
            // without LIBRARY compile guard,
            // and containing DEBUG guard
            TryGetTestFilesPath(out string fileDir);
            Uri mainFile = new(Path.Combine(fileDir, "cs", "test_library_as_code", "Main.cs"));
            Uri otherFile = new(Path.Combine(fileDir, "cs", "test_library_as_code", "Types.cs"));

            Code code = csharp.CreateCode(mainFile);
            code.Text.References.Add(new SourceCode(otherFile));

            int _add_;
            double _solve_;

            var ctx = new DebugContext
            {
                AutoApplyParams = true,
                Outputs =
                {
                    [nameof(_add_)] = 0,
                    [nameof(_solve_)] = 0d,
                }
            };

            code.DebugControls = new DebugContinueAllControls();
            Assert.DoesNotThrow(() => code.Debug(ctx));

            Assert.IsTrue(ctx.Outputs.TryGet(nameof(_add_), out _add_));
            Assert.AreEqual(500, _add_);

            Assert.IsTrue(ctx.Outputs.TryGet(nameof(_solve_), out _solve_));
            Assert.AreEqual(42, _solve_);
        }

        [Test]
        public void TestCSharp_DebugCompile_ScriptInstance()
        {
            var script = new Grasshopper1Script(@"// #! csharp
// Grasshopper Script Instance
#region Usings
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
#endregion

public class Script_Instance : GH_ScriptInstance
{
    #region Notes
    /* 
      Members:
        RhinoDoc RhinoDocument
        GH_Document GrasshopperDocument
        IGH_Component Component
        int Iteration

      Methods (Virtual & overridable):
        Print(string text)
        Print(string format, params object[] args)
        Reflect(object obj)
        Reflect(object obj, string method_name)
    */
    #endregion

    private void RunScript(object x, object y, ref object a)
    {
        // Write your logic here
        a = null;
    }
}
");

            Code code = script.CreateCode();
            code.DebugControls = new DebugContinueAllControls();
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        static string GetScriptClassSource(Code code)
        {
            code.Text.TryGetTransformed(new RunContext(), out string scriptClassSource);
            return scriptClassSource;
        }

        static IEnumerable<TestCaseData> GetScriptClassSourceCases()
        {
            yield return new(@"
#region Usings
using System;
#endregion

__context__.Outputs[""__gh_scriptinstance__""] = new Script_Instance();class Script_Instance : RhinoCodePlatform.Rhino3D.Languages.GH1.Grasshopper1ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        a = default;
    }
}
",
@"
// #region Usings
using System;
// #endregion

sealed class __RhinoCodeScript__{[Rhino.Runtime.Code.Execution.SourceFrameAttribute(""Main()"")]
public void __RunScript__(Rhino.Runtime.Code.IThisCode __this__,Rhino.Runtime.Code.Execution.RunContext __context__){
__context__.Outputs[""__gh_scriptinstance__""] = new Script_Instance();
}
}
class Script_Instance : RhinoCodePlatform.Rhino3D.Languages.GH1.Grasshopper1ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        a = default;
    }
}

")
            { TestName = "TestCSharp_ScriptClassSource_RegionBeforeStatement" };
        }

        [Test, TestCaseSource(nameof(GetScriptClassSourceCases))]
        public void TestCSharp_ScriptClassSource(string source, string expected)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);

            string scriptClassSource = GetScriptClassSource(code);
            // TestContext.Progress.WriteLine(scriptClassSource.Replace("\"", "\"\""));
            Assert.AreEqual(expected, scriptClassSource);
        }

        [Test]
        public void TestCSharp_CompileGuard_Specific()
        {
            int major = RhinoApp.Version.Major;
            int minor = RhinoApp.Version.Minor;

            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode($@"
using System;

result = false;
#if RHINO_{major}_{minor}
result = true;
#endif
");

            RunContext ctx = GetRunContext(captureStdout: false);

            ctx.AutoApplyParams = true;
            ctx.Outputs["result"] = default;

            Assert.DoesNotThrow(() => code.Run(ctx));
            Assert.True(ctx.Outputs.TryGet("result", out bool data));
            Assert.True(data);
        }

        [Test]
        public void TestCSharp_Compile_LastInlineComment()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85148
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(@"
using System;
Console.WriteLine(); // Comment");

            Assert.DoesNotThrow(() => code.Build(new BuildContext()));
        }

        [Test]
        public void TestCSharp_Complete_ScriptInstance_XformerStack()
        {
            // this is a test to make sure C# autocompletion transformer stack
            // is processing in correct order
            string s = @"// #! csharp
using System;
using Rhino.";
            Code code = new Grasshopper1Script(s + @"
using Grasshopper;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
    }
}
").CreateCode();

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains(nameof(Rhino.Geometry), names);
            Assert.Contains(nameof(Rhino.Display), names);
            Assert.Contains(nameof(Rhino.Runtime), names);
            Assert.Contains(nameof(Rhino.UI), names);
        }

        [Test]
        public void TestCSharp_ContextTracking()
        {
            const int THREAD_COUNT = 5;
            const string CID_NAME = "__cid__";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode($@"
using System;
{CID_NAME} = __context__.Id.Id;
");

            code.Outputs.Add(CID_NAME);

            using RunGroup group = code.RunWith("test");
            int counter = 0;
            Parallel.For(0, THREAD_COUNT, (i) =>
            {
                var ctx = new RunContext($"Thread {i}")
                {
                    Outputs = { [CID_NAME] = Guid.Empty }
                };

                code.Run(ctx);

                Assert.IsTrue(ctx.Outputs.TryGet(CID_NAME, out Guid cid));
                Assert.AreEqual(ctx.Id.Id, cid);
                Interlocked.Increment(ref counter);
            });

            Assert.AreEqual(THREAD_COUNT, counter);
        }

        [Test]
        public void TestCSharp_ContextTracking_CurrentContext()
        {
            const int THREAD_COUNT = 5;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(@"
// async: true
using System.Threading.Tasks;
await Task.Delay(1000);
");

            using RunGroup group = code.RunWith("test");
            int counter = 0;
            Parallel.For(0, THREAD_COUNT, (i) =>
            {
                var ctx = new RunContext($"Thread {i}");
                _ = code.RunAsync(ctx);

                Assert.AreEqual(ctx.Id, code.ContextTracker.CurrentContextId);
                Interlocked.Increment(ref counter);
            });

            Assert.AreEqual(THREAD_COUNT, counter);
        }

        [Test]
        public void TestCSharp_ContextTracking_MainContext()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

var ts = new List<Task>();
ts.Add(Task.Run(T.Work));
ts.Add(Task.Run(T.Work));
Task.WaitAll(ts.ToArray());

static class T
{
    public static void Work()
    {
        Pass(); // line 17
    }
    public static void Pass() {}
}
");

            int counter = 0;
            var dctx = new DebugContext();
            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 17));
            controls.Paused += (c) =>
            {
                ContextIdentity context = c.Results.CurrentContext;
                Assert.AreEqual(dctx.Id, context);
                counter++;
            };

            code.DebugControls = controls;
            code.Debug(dctx);

            Assert.True(controls.Pass);
            Assert.AreEqual(2, counter);
        }

        [Test]
        public void TestCSharp_ContextTracking_GroupContext_Many()
        {
            const int THREAD_COUNT = 5;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

var ts = new List<Task>();
ts.Add(Task.Run(T.Work));
ts.Add(Task.Run(T.Work));
Task.WaitAll(ts.ToArray());

static class T
{
    public static void Work()
    {
        Pass(); // line 17
    }
    public static void Pass() {}
}
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 17));

            code.DebugControls = controls;

            using DebugGroup group = code.DebugWith("test");
            int counter = 0;
            Parallel.For(0, THREAD_COUNT, (i) =>
            {
                var dctx = new DebugContext($"Thread {i}");
                controls.Paused += (c) =>
                {
                    ContextIdentity context = c.Results.CurrentContext;
                    Assert.AreEqual(group.Context.Id, context);
                };

                code.Debug(dctx);
                Interlocked.Increment(ref counter);
            });

            Assert.AreEqual(THREAD_COUNT, counter);
            Assert.True(controls.Pass);
        }

        [Test]
        public void TestCSharp_ContextTracking_FirstContext_Many()
        {
            //NOTE:
            // see notes on Code.ContextTracker.CurrentContext
            const int THREAD_COUNT = 25;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

var ts = new List<Task>();
ts.Add(Task.Run(T.Work));
ts.Add(Task.Run(T.Work));
Task.WaitAll(ts.ToArray());

static class T
{
    public static void Work()
    {
        Pass(); // line 17
    }
    public static void Pass() {}
}
");

            var controls = new DebugPauseDetectControls();
            controls.ExpectPause(new CodeReferenceBreakpoint(code, 17));

            code.DebugControls = controls;

            int counter = 0;
            var contexts = new ConcurrentBag<ContextIdentity>();
            Parallel.For(0, THREAD_COUNT, (i) =>
            {
                var dctx = new DebugContext($"Thread {i}");
                contexts.Add(dctx.Id);

                controls.Paused += (c) =>
                {
                    ContextIdentity context = c.Results.CurrentContext;
                    Assert.Contains(context, contexts);
                };

                code.Debug(dctx);
                Interlocked.Increment(ref counter);
            });

            Assert.AreEqual(THREAD_COUNT, counter);
            Assert.True(controls.Pass);
        }

        static IEnumerable<TestCaseData> GetL2Sources()
        {
            yield return new(@"
void Test() {      // LINE 2
    int m = 42;    // LINE 3
}
Test();            // LINE 5
", new StackAction[]
            {
                // start
                new (StackActionKind.Pushed, ExecEvent.Call, 5, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 5, ExecEvent.Line, 5),
                // entering level 2
                new (StackActionKind.Pushed, ExecEvent.Call, 2, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 2, ExecEvent.Line, 3),
                new (StackActionKind.Swapped, ExecEvent.Line, 3, ExecEvent.Return, 3),
                // returning to level 1
                new (StackActionKind.Swapped, ExecEvent.Line, 5, ExecEvent.Return, 5)
            })
            { TestName = "TestCSharp_DebugTracing_StackWatch_Function_L2_CompactBrace" };

            yield return new(@"
void Test()        // LINE 2
{
    int m = 42;    // LINE 4
}
Test();            // LINE 6
", new StackAction[]
            {
                // start
                new (StackActionKind.Pushed, ExecEvent.Call, 6, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 6, ExecEvent.Line, 6),
                // entering level 2
                new (StackActionKind.Pushed, ExecEvent.Call, 2, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 2, ExecEvent.Line, 4),
                new (StackActionKind.Swapped, ExecEvent.Line, 4, ExecEvent.Return, 4),
                // returning to level 1
                new (StackActionKind.Swapped, ExecEvent.Line, 6, ExecEvent.Return, 6)
            })
            { TestName = "TestCSharp_DebugTracing_StackWatch_Function_L2_ExpandedBrace" };

            yield return new(@"
void Test()        // LINE 2
{ int m = 42;      // LINE 3
}
Test();            // LINE 5
", new StackAction[]
            {
                // start
                new (StackActionKind.Pushed, ExecEvent.Call, 5, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 5, ExecEvent.Line, 5),
                // entering level 2
                new (StackActionKind.Pushed, ExecEvent.Call, 2, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 2, ExecEvent.Line, 3),
                new (StackActionKind.Swapped, ExecEvent.Line, 3, ExecEvent.Return, 3),
                // returning to level 1
                new (StackActionKind.Swapped, ExecEvent.Line, 5, ExecEvent.Return, 5)
            })
            { TestName = "TestCSharp_DebugTracing_StackWatch_Function_L2_ExpandedBraceSameLine" };
        }

        [Test, TestCaseSource(nameof(GetL2Sources))]
        public void TestCSharp_DebugTracing_StackWatch_Function_L2(string source, StackAction[] actions)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);
            var controls = new DebugStackActionsWatcher(TestContext.Progress.WriteLine, Assert.AreEqual);
            foreach (StackAction action in actions)
                controls.Add(action);

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
            Assert.IsTrue(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugTracing_StackWatch_Function_L3()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
            @"
void Test2() {     // LINE 2
    int m = 42;    // LINE 3
}
void Test() {      // LINE 5
    Test2();       // LINE 6
}
Test();            // LINE 8
");
            var controls = new DebugStackActionsWatcher(TestContext.Progress.WriteLine, Assert.AreEqual)
            {
                // start
                new (StackActionKind.Pushed, ExecEvent.Call, 8, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 8, ExecEvent.Line, 8),
                // entering level 2
                new (StackActionKind.Pushed, ExecEvent.Call, 5, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 5, ExecEvent.Line, 6),
                // entering level 3
                new (StackActionKind.Pushed, ExecEvent.Call, 2, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 2, ExecEvent.Line, 3),
                new (StackActionKind.Swapped, ExecEvent.Line, 3, ExecEvent.Return, 3),
                // returning to level 2
                new (StackActionKind.Swapped, ExecEvent.Line, 6, ExecEvent.Return, 6),
                // returning to level 1
                new (StackActionKind.Swapped, ExecEvent.Line, 8, ExecEvent.Return, 8),
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
            Assert.IsTrue(controls.Pass);
        }

        static IEnumerable<TestCaseData> GetLoopVariableSources()
        {
            const string INDEX_VAR = "i";
            const string SUM_VAR = "sum";

            yield return new($@"
using System;
using System.Linq;

int {SUM_VAR} = 0;
for (int {INDEX_VAR} = 0; i < 3; i++) // line 6
{{
    {SUM_VAR} += {INDEX_VAR};   // line 8
}}
", INDEX_VAR, SUM_VAR) { TestName = "TestCSharp_DebugTracing_LoopVariable_ForLoop" };

            yield return new($@"
using System;
using System.Linq;

int {SUM_VAR} = 0;
foreach (int {INDEX_VAR} in Enumerable.Range(0, 3)) // line 6
{{
    {SUM_VAR} += {INDEX_VAR};   // line 8
}}
", INDEX_VAR, SUM_VAR) { TestName = "TestCSharp_DebugTracing_LoopVariable_ForEachLoop" };
        }

        [Test, TestCaseSource(nameof(GetLoopVariableSources))]
        public void TestCSharp_DebugTracing_LoopVariable(string source, string index, string sum)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85276
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);

            ExecSlot getIndex(ExecFrame frame)
            {
                return frame.GetSlots().FirstOrDefault(r => r.Id.Identifier == index);
            }

            ExecSlot getSum(ExecFrame frame)
            {
                return frame.GetSlots().FirstOrDefault(r => r.Id.Identifier == sum);
            }

            int bp6Counter = -1;
            int bp8Counter = 0;
            var bp6 = new CodeReferenceBreakpoint(code, 6);
            var bp8 = new CodeReferenceBreakpoint(code, 8);

            ExecFrame prevFrame = ExecFrame.Empty;
            var controls = new DebugContinueAllControls();
            controls.Breakpoints.Add(bp6);
            controls.Breakpoints.Add(bp8);
            controls.Paused += (IDebugControls c) =>
            {
                if (c.Results.CurrentThread.CurrentFrame is ExecFrame frame
                        && ExecEvent.Line == frame.Event)
                {
                    if (bp6.Matches(frame))
                    {
                        switch (bp6Counter)
                        {
                            // first arrive at line 6
                            // i does not exist
                            case -1:
                                ExecSlot er = getIndex(frame);
                                Assert.IsNull(er);
                                break;

                            // i = 0
                            case 0:
                                ExecSlot er0 = getIndex(frame);
                                Assert.IsInstanceOf<ExecSlot>(er0);
                                // i does not exist in previous frame
                                Assert.IsFalse(frame.HasModified(er0, prevFrame));
                                Assert.IsTrue(er0.TryGetValue(out int v0));
                                Assert.AreEqual(0, v0);
                                break;

                            // i = 1
                            case 1:
                                ExecSlot er1 = getIndex(frame);
                                Assert.IsFalse(frame.HasModified(er1, prevFrame));
                                Assert.IsTrue(er1.TryGetValue(out int v1));
                                Assert.AreEqual(1, v1);

                                ExecSlot ers1 = getSum(frame);
                                Assert.IsTrue(frame.HasModified(ers1, prevFrame));      // sum is modified!
                                Assert.IsTrue(ers1.TryGetValue(out int sum1));
                                Assert.AreEqual(1, sum1);
                                break;

                            // i = 2
                            case 2:
                                ExecSlot er2 = getIndex(frame);
                                Assert.IsFalse(frame.HasModified(er2, prevFrame));
                                Assert.IsTrue(er2.TryGetValue(out int v2));
                                Assert.AreEqual(2, v2);

                                ExecSlot ers2 = getSum(frame);
                                Assert.IsTrue(frame.HasModified(ers2, prevFrame));      // sum is modified!
                                Assert.IsTrue(ers2.TryGetValue(out int sum2));
                                Assert.AreEqual(3, sum2);
                                break;

                            // breakpoint 6 will never see i as 2
                            default:
                                Assert.Fail("breakpoint 6 should never see i as 2");
                                break;
                        }
                        bp6Counter++;
                    }

                    else
                        if (bp8.Matches(frame))
                        {
                            switch (bp8Counter)
                            {
                                // first arrive at line 8
                                // i = 0
                                case 0:
                                    ExecSlot er0 = getIndex(frame);
                                    // csharp does not stop twice on for loop so
                                    // i is not available in frame previous to this
                                    Assert.IsFalse(frame.HasModified(er0, prevFrame));
                                    Assert.IsTrue(er0.TryGetValue(out int v0));
                                    Assert.AreEqual(0, v0);
                                    break;

                                // i = 1
                                case 1:
                                    ExecSlot er1 = getIndex(frame);
                                    Assert.IsTrue(frame.HasModified(er1, prevFrame));      // i is modified!
                                    Assert.IsTrue(er1.TryGetValue(out int v1));
                                    Assert.AreEqual(1, v1);

                                    ExecSlot ers0 = getSum(frame);
                                    Assert.IsInstanceOf<ExecSlot>(ers0);
                                    Assert.IsFalse(frame.HasModified(ers0, prevFrame));
                                    Assert.IsTrue(ers0.TryGetValue(out int sum0));
                                    Assert.AreEqual(0, sum0);
                                    break;

                                // i = 2
                                case 2:
                                    ExecSlot er2 = getIndex(frame);
                                    Assert.IsTrue(frame.HasModified(er2, prevFrame));      // i is modified!
                                    Assert.IsTrue(er2.TryGetValue(out int v2));
                                    Assert.AreEqual(2, v2);

                                    ExecSlot ers1 = getSum(frame);
                                    // sum is not modified since it was 1 on entering loop on previous pause
                                    Assert.IsFalse(frame.HasModified(ers1, prevFrame));
                                    Assert.IsTrue(ers1.TryGetValue(out int sum1));
                                    Assert.AreEqual(1, sum1);
                                    break;

                                // breakpoint 8 will never see sum as 2
                                default:
                                    Assert.Fail("breakpoint 8 should never see sum as 2");
                                    break;
                            }
                            bp8Counter++;
                        }

                    prevFrame = frame;
                }
            };
            code.DebugControls = controls;
            code.Debug(new DebugContext());

            Assert.AreEqual(-1 + 4, bp6Counter);
            Assert.AreEqual(3, bp8Counter);
        }

        static IEnumerable<TestCaseData> GetDebugTracingIfStatementCases()
        {
            const string L = "using System.Linq;\nvar list = new System.Collections.Generic.List<int>{1};\nint n = 0;\n";

            yield return new("using System.Linq;\nint n = 0;\nif (n > 0) n++;\n") { TestName = "TestCSharp_DebugTracing_If_PlainCondition" };
            yield return new(L + "if (list.Any(x => x.Equals(1))) n++;\n") { TestName = "TestCSharp_DebugTracing_If_LambdaInvocationBody" };
            yield return new(L + "if (list.Any(x => x > 0)) n++;\n") { TestName = "TestCSharp_DebugTracing_If_LambdaCondition" };
            yield return new(L + "if (list.Any(x => x > 0)) { n++; }\n") { TestName = "TestCSharp_DebugTracing_If_LambdaCondition_Block" };
            yield return new(L + "if (list.Any(x => x > 0)) n++; else n--;\n") { TestName = "TestCSharp_DebugTracing_If_LambdaCondition_Else" };
            yield return new("int n = 0;\nif (n > 0) n++;\nelse if (n < 0) n--;\n") { TestName = "TestCSharp_DebugTracing_ElseIf_PlainConditions" };
            yield return new(L + "if (n > 0) n++;\nelse if (list.Any(x => x > 0)) n--;\n") { TestName = "TestCSharp_DebugTracing_ElseIf_LambdaCondition" };
            yield return new(L + "if (list.Any(x => x > 0)) { if (n == 0) n++; }\n") { TestName = "TestCSharp_DebugTracing_If_NestedInLambdaConditionBody" };
            yield return new(L + "while (list.Any(x => x > n)) n++;\n") { TestName = "TestCSharp_DebugTracing_While_LambdaCondition" };
            yield return new("var d = new System.Collections.Generic.Dictionary<int,int> { [0] = 42 };\n"
                           + "if (d.TryGetValue(0, out int v1)\n      && d.TryGetValue(0, out int v2))\n{\n  System.Console.WriteLine(v1);\n  System.Console.WriteLine(v2);\n}\n"
                           + "else\n{\n  System.Console.WriteLine(\"else\");\n}\n") { TestName = "TestCSharp_DebugTracing_If_OutVarsNotInElse" };
            yield return new("object o = 1;\nint n = 0;\nif (o is int i && i > 0) n++; else n--;\n") { TestName = "TestCSharp_DebugTracing_If_PatternVarNotInElse" };
            yield return new("int n = 0;\nusing (var s = new System.IO.MemoryStream()) if (s.Length == 0) n++;\n") { TestName = "TestCSharp_DebugTracing_Using_IfBody" };
        }

        [Test, TestCaseSource(nameof(GetDebugTracingIfStatementCases))]
        public void TestCSharp_DebugTracing_IfStatement(string source)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99122
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);

            code.DebugControls = new DebugContinueAllControls();

            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StackWatch_L1_Single()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
int m = 42;
");
            var controls = new DebugStackActionsWatcher(TestContext.Progress.WriteLine, Assert.AreEqual)
            {
                new (StackActionKind.Pushed, ExecEvent.Call, 2, 0, 0),
                new (StackActionKind.Swapped, ExecEvent.Call, 2, ExecEvent.Line, 2),
                new (StackActionKind.Swapped, ExecEvent.Line, 2, ExecEvent.Return, 2)
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
            Assert.IsTrue(controls.Pass);
        }

        [Test]
        public void TestCSharp_DebugTracing_L1()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Test() {      // LINE 2
    int m = 42;    // LINE 3
}
Test();            // LINE 5
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                    new ( 3, ExecEvent.Line, DebugAction.StepOut),
                new ( 5, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 5));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L1_DoBlock()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Test() {      // LINE 2
    int m = 42;    // LINE 3
}
Test();            // LINE 5
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                    new ( 3, ExecEvent.Line, DebugAction.StepOut),
                new ( 5, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 5));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L1_WithStructuredTrivia()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
            @"
using System;

#if DEBUG

int a = 42;         // LINE 6

#else
int a = 0;          // LINE 9
#endif
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (6, ExecEvent.Line, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 6));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L1_Lambda_Return()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"using System;

Func<int> c1 = () =>
{
    return 42;                // LINE 5
};

c1();                         // LINE 8
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 8, ExecEvent.Line, DebugAction.StepIn),
                    new ( 5, ExecEvent.Line, DebugAction.StepIn),
                new ( 8, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 8));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L2()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Test2() {
    int a = 42;     // LINE 3
}
void Test() {
    Test2();        // LINE 6
}
Test();             // LINE 8
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 8, ExecEvent.Line, DebugAction.StepIn),
                    new ( 6, ExecEvent.Line, DebugAction.StepIn),
                        new ( 3, ExecEvent.Line, DebugAction.StepOut),
                    new ( 6, ExecEvent.Return, DebugAction.StepOut),
                new ( 8, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 8));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L2_Class()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
class Test2 {
    public Test2() {
        int m = 42;         // LINE 4
    }
}
void Test() {
    var t = new Test2();    // LINE 8
}
Test();                     // LINE 10
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 10, ExecEvent.Line, DebugAction.StepIn),
                    new ( 8, ExecEvent.Line, DebugAction.StepIn),
                        new ( 4, ExecEvent.Line, DebugAction.StepOut),
                    new ( 8, ExecEvent.Return, DebugAction.StepOut),
                new ( 10, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 10));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L2_WithStructuredTrivia()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
            @"
using System;

int Add(int x, int y)
{
#if DEBUG


    return 500;         // LINE 9


#else
    return x + y + 10;
#endif
}

Add(21, 21);            // LINE 17
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (17, ExecEvent.Line, DebugAction.StepIn),
                    new ( 9, ExecEvent.Line, DebugAction.StepOut),
                new (17, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 17));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L2_Lambda_Return()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"using System;

Func<int> c2 = () => {
    return 42;                // LINE 4
};

Func<int> c1 = () =>
{
    return c2();              // LINE 9
};

c1();                         // LINE 12
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (12, ExecEvent.Line, DebugAction.StepIn),
                    new ( 9, ExecEvent.Line, DebugAction.StepIn),
                        new ( 4, ExecEvent.Line, DebugAction.StepIn),
                    new ( 9, ExecEvent.Return, DebugAction.StepOut),
                new (12, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 12));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L3_Return()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
double ComputeThat(double x) {
    return x + 21;                  // LINE 3
}
double ComputeThis(double x)
{
    return ComputeThat(x);          // LINE 7
}
void Compute()
{
    ComputeThis(21);                // LINE 11
}
Compute();                          // LINE 13
");


            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 13, ExecEvent.Line, DebugAction.StepIn),
                    new ( 11, ExecEvent.Line, DebugAction.StepIn),
                        new ( 7, ExecEvent.Line, DebugAction.StepIn),
                            new ( 3, ExecEvent.Line, DebugAction.StepOver),
                        new ( 7, ExecEvent.Return, DebugAction.StepOut),
                    new ( 11, ExecEvent.Return, DebugAction.StepOut),
                new ( 13, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 13));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L3_Return_Middle()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
double ComputeThat(double x) {
    return x + 21;                  // LINE 3
}
double ComputeThis(double x)
{
    if (x == 42)
        return ComputeThat(x);      // LINE 8
    
    return 42;
}
void Compute()
{
    ComputeThis(42);                // LINE 14

    return;
}
Compute();                          // LINE 18
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 18, ExecEvent.Line, DebugAction.StepIn),
                    new ( 14, ExecEvent.Line, DebugAction.StepIn),
                        new ( 7, ExecEvent.Line, DebugAction.StepOver),
                        new ( 8, ExecEvent.Line, DebugAction.StepIn),
                            new ( 3, ExecEvent.Line, DebugAction.StepOver),
                        new ( 8, ExecEvent.Return, DebugAction.StepOut),
                    new ( 14, ExecEvent.Return, DebugAction.StepOut),
                new ( 18, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L3_Return_End()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
double ComputeThat(double x) {
    return x + 21;                  // LINE 3
}
double ComputeThis(double x)
{
    if (x == 42)
        return ComputeThat(x);      // LINE 8
    
    return 42;
}
void Compute()
{
    ComputeThis(21);                // LINE 14

    return;
}
Compute();                          // LINE 18
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 18, ExecEvent.Line, DebugAction.StepIn),
                    new ( 14, ExecEvent.Line, DebugAction.StepIn),
                        new ( 7, ExecEvent.Line, DebugAction.StepOver),
                        new ( 10, ExecEvent.Line, DebugAction.StepIn),
                    new ( 14, ExecEvent.Return, DebugAction.StepOut),
                new ( 18, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_L3_Lambda_Return()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"using System;

Func<int> c3 = () => {
    return 42;                // LINE 4
};

Func<int> c2 = () =>
{
    return c3();              // LINE 9
};

Func<int> c1 = () =>
{
    return c2();              // LINE 14
};

c1();                         // LINE 17
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (17, ExecEvent.Line, DebugAction.StepIn),
                    new (14, ExecEvent.Line, DebugAction.StepIn),
                        new ( 9, ExecEvent.Line, DebugAction.StepIn),
                            new ( 4, ExecEvent.Line, DebugAction.StepIn),
                        new ( 9, ExecEvent.Return, DebugAction.StepOut),
                    new (14, ExecEvent.Return, DebugAction.StepOut),
                new (17, ExecEvent.Return, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 17));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}:] !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepIn()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Foo() {
    var m = 12;                         // LINE 3
}
class Test {
    public Test() {
        var some_value = 12;            // LINE 7
    }
}
void func_call_test() {
    void nested_func_call_test() {      // LINE 11
        var d = new Test();             // LINE 12
        Foo();                          // LINE 13
    }
    Foo();                              // LINE 15
    nested_func_call_test();            // LINE 16
}
func_call_test();                       // LINE 18
Foo();                                  // LINE 19
");


            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                // func_call_test()
                new (18, ExecEvent.Line, DebugAction.StepIn),
                new (11, ExecEvent.Line, DebugAction.StepIn),
                new (15, ExecEvent.Line, DebugAction.StepIn),
                // Foo()
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new (15, ExecEvent.Return, DebugAction.StepIn),
                new (16, ExecEvent.Line, DebugAction.StepIn),
                // nested_func_call_test()
                new (12, ExecEvent.Line, DebugAction.StepIn),
                // Test.__init__()
                new ( 7, ExecEvent.Line, DebugAction.StepIn),
                new (12, ExecEvent.Return, DebugAction.StepIn),
                // Foo()
                new (13, ExecEvent.Line, DebugAction.StepIn),
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new (13, ExecEvent.Return, DebugAction.StepIn),
                new (16, ExecEvent.Return, DebugAction.StepIn),
                new (18, ExecEvent.Return, DebugAction.StepIn),
                // Foo()
                new (19, ExecEvent.Line, DebugAction.StepIn),
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new (19, ExecEvent.Return, DebugAction.StepIn),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepIn_Recursive()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void recursive(int a) {
    if (a == 0)             // LINE 3
        return;             // LINE 4
    recursive(a - 1);       // LINE 5
}
recursive(5);               // LINE 7
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 7, ExecEvent.Line, DebugAction.StepIn),

                // 5
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                // 4
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                // 3
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                // 2
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                // 1
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepIn),
                // 0
                new ( 3, ExecEvent.Line, DebugAction.StepIn),
                new ( 4, ExecEvent.Line, DebugAction.StepIn),

                // unroll
                new ( 5, ExecEvent.Return, DebugAction.StepIn), //1
                new ( 5, ExecEvent.Return, DebugAction.StepIn), //2
                new ( 5, ExecEvent.Return, DebugAction.StepIn), //3
                new ( 5, ExecEvent.Return, DebugAction.StepIn), //4
                new ( 5, ExecEvent.Return, DebugAction.StepIn), //5

                new ( 7, ExecEvent.Return, DebugAction.StepIn),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 7));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOut()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Foo() {
    var m = 12;                         // LINE 3
}
class Test {
    public Test() {
        var some_value = 12;            // LINE 7
    }
}
void func_call_test() {
    void nested_func_call_test() {      // LINE 11
        var d = new Test();             // LINE 12
        Foo();                          // LINE 13
    }
    Foo();                              // LINE 15
    nested_func_call_test();            // LINE 16
}
func_call_test();                       // LINE 18
Foo();                                  // LINE 19
");


            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (18, ExecEvent.Line, DebugAction.StepIn),
                new (11, ExecEvent.Line, DebugAction.StepOver),
                new (15, ExecEvent.Line, DebugAction.StepOver),
                new (16, ExecEvent.Line, DebugAction.StepIn),
                new (12, ExecEvent.Line, DebugAction.StepIn),

                // step out
                new ( 7, ExecEvent.Line, DebugAction.StepOut),
                new (12, ExecEvent.Return, DebugAction.StepOut),
                new (16, ExecEvent.Return, DebugAction.StepOut),
                new (18, ExecEvent.Return, DebugAction.StepOut),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOver_Exception_Handled()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error_inner()
{
    try                                             // LINE 5
    {
        throw new Exception(""Handled Error"");     // LINE 7
    }
    catch {}
}
void func_test_error()
{
    func_test_error_inner();                        // LINE 13
}
func_test_error();                                  // LINE 15
func_test_error();                                  // LINE 16
");


            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (15, ExecEvent.Line, DebugAction.StepOver),
                new (16, ExecEvent.Line, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 15));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOut_L1()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
class Test {
    public Test() {
        var some_value = 12;    // LINE 4
    }
}

var d = new Test();             // LINE 8
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 8, ExecEvent.Line, DebugAction.StepOut),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 8));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOut_L2()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Foo() {
    var m = 12;                         // LINE 3
}
class Test {
    public Test() {
        var some_value = 12;            // LINE 7
    }
}
void func_call_test() {
    void nested_func_call_test() {      // LINE 11
        var d = new Test();             // LINE 12
        Foo();                          // LINE 13
    }
    Foo();                              // LINE 15
    nested_func_call_test();            // LINE 16
}
func_call_test();                       // LINE 18
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                // func_call_test()
                new (18, ExecEvent.Line, DebugAction.StepIn),
                new (11, ExecEvent.Line, DebugAction.StepOver),
                new (15, ExecEvent.Line, DebugAction.StepOut),
                new (18, ExecEvent.Return, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOut_L3()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Foo() {
    var m = 12;                         // LINE 3
}
class Test {
    public Test() {
        var some_value = 12;            // LINE 7
    }
}
void func_call_test() {
    void nested_func_call_test() {      // LINE 11
        var d = new Test();             // LINE 12
        Foo();                          // LINE 13
    }
    Foo();                              // LINE 15
    nested_func_call_test();            // LINE 16
}
func_call_test();                       // LINE 18
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (18, ExecEvent.Line, DebugAction.StepIn),
                new (11, ExecEvent.Line, DebugAction.StepOver),
                new (15, ExecEvent.Line, DebugAction.StepOver),
                new (16, ExecEvent.Line, DebugAction.StepIn),
                new (12, ExecEvent.Line, DebugAction.StepOut),
                new (16, ExecEvent.Return, DebugAction.StepOver),
                new (18, ExecEvent.Return, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOut_L3_LastLine()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void Foo() {
    var m = 12;                         // LINE 3
}
class Test {
    public Test() {
        var some_value = 12;            // LINE 7
    }
}
void func_call_test() {
    void nested_func_call_test() {      // LINE 11
        var d = new Test();             // LINE 12
        Foo();                          // LINE 13
    }
    Foo();                              // LINE 15
    nested_func_call_test();            // LINE 16
}
func_call_test();                       // LINE 18
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (18, ExecEvent.Line, DebugAction.StepIn),
                new (11, ExecEvent.Line, DebugAction.StepOver),
                new (15, ExecEvent.Line, DebugAction.StepOver),
                new (16, ExecEvent.Line, DebugAction.StepIn),
                new (12, ExecEvent.Line, DebugAction.StepOver),
                new (13, ExecEvent.Line, DebugAction.StepOut),
                new (16, ExecEvent.Return, DebugAction.StepOver),
                new (18, ExecEvent.Return, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 18));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOver_L1()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
void func_call_test() {
    var m = 12;                     // LINE 3
}

func_call_test();                   // LINE 6
func_call_test();                   // LINE 7
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 6));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        static IEnumerable<TestCaseData> GetStepOverForLoopsCases()
        {
            yield return new(@"
void Foo() {
    var m = 12;              // LINE 3
}

for(int i =0; i < 2; i++) Foo();  // LINE 6

Foo();                       // LINE 8
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForLoop_NoBlock" };

            yield return new(@"
void Foo() {
    var m = 12;              // LINE 3
}

for(int i =0; i < 2; i++)    // LINE 6
    Foo();                   // LINE 7

Foo();                       // LINE 9
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new ( 9, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForLoop_NoBlockExpanded" };

            yield return new(@"
void Foo() {
    var m = 12;              // LINE 3
}

for(int i =0; i < 2; i++) {  // LINE 6
    Foo();                   // LINE 7
}

Foo();                       // LINE 10
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new (10, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForLoop_CompactBrace" };

            yield return new(
@"
void Foo() {
    var m = 12;              // LINE 3
}

for(int i =0; i < 2; i++)    // LINE 6
{
    Foo();                   // LINE 8
}

Foo();                       // LINE 11
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new (11, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForLoop_ExpandedBrace" };

            yield return new(
@"
void Foo() {
    var m = 12;              // LINE 3
}

for(int i =0; i < 2; i++)    // LINE 6
{ Foo();                     // LINE 7
}

Foo();                       // LINE 10
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new (10, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForLoop_ExpandedBraceSameLine" };

            yield return new(
@"
void Foo() {
    var m = 12;              // LINE 3
}

for(int i =0; i < 2; i++)    // LINE 6
{
    int f = 42;              // LINE 8
    Foo();                   // LINE 9
}

Foo();                       // LINE 10
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 9, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 9, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new (12, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForLoop_WithVariableInLoopScope" };
        }

        [Test, TestCaseSource(nameof(GetStepOverForLoopsCases))]
        public void TestCSharp_DebugTracing_StepOver_ForLoop(string source, ExpectedPauseEventStep[] actions)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>();
            foreach (ExpectedPauseEventStep step in actions)
                controls.Add(step);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 6));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        static IEnumerable<TestCaseData> GetStepOverForEachLoopsCases()
        {
            yield return new(@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3)) total += i;   // line 6

int f = total;
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 2
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForEachLoop_NoBlock" };

            yield return new(@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3))   // line 6
    total += i;   // line 7

int f = total;
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 2
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new ( 9, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForEachLoop_NoBlockExpanded" };

            yield return new(@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3)) { // LINE 6
    total += i;   // line 7
}
int f = total;
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 2
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new ( 9, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForEachLoop_CompactBrace" };

            yield return new(
@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3)) // LINE 6
{
    total += i;   // line 8
}
int f = total;
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 2
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new (10, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForEachLoop_ExpandedBrace" };

            yield return new(
@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3)) // LINE 6
{ total += i;   // line 7
}
int f = total;
", new ExpectedPauseEventStep[]
            {
                // before
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 0
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // 2
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),

                // after
                new ( 9, ExecEvent.Line, DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_ForEachLoop_ExpandedBraceSameLine" };
        }

        [Test, TestCaseSource(nameof(GetStepOverForEachLoopsCases))]
        public void TestCSharp_DebugTracing_StepOver_ForEachLoop(string source, ExpectedPauseEventStep[] actions)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>();
            foreach (ExpectedPauseEventStep step in actions)
                controls.Add(step);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 6));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;

            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOver_WhileLoop()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
int m = 2;
while(m > 0) {
    m -= 1;
}
int f = m;
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                // before
                new (3, ExecEvent.Line, DebugAction.StepOver),

                // 2
                new (4, ExecEvent.Line, DebugAction.StepOver),
                new (3, ExecEvent.Line, DebugAction.StepOver),

                // 1
                new (4, ExecEvent.Line, DebugAction.StepOver),
                new (3, ExecEvent.Line, DebugAction.StepOver),

                // after
                new (6, ExecEvent.Line, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 3));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        static IEnumerable<TestCaseData> GetStepOverLoopSlotsCases()
        {
            // for: loop line shows the value from the pass that just ended; body shows the new one
            yield return new(@"
int sum = 0;                            // LINE 2
for (int i = 0; i < 3; i++)             // LINE 3
{                                       // LINE 4
    sum += i;                           // LINE 5
}                                       // LINE 6
int done = sum;                         // LINE 7
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=2 sum=3", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "sum=3", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Basic" };

            // foreach: loop line shows the item from the pass that just ended; body shows the new one
            yield return new(@"
int sum = 0;                            // LINE 2
foreach (int i in new[] { 0, 1, 2 })    // LINE 3
{                                       // LINE 4
    sum += i;                           // LINE 5
}                                       // LINE 6
int done = sum;                         // LINE 7
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=2 sum=3", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "sum=3", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_ForEach_Basic" };

            // while: one stop on the loop line before each condition check, including the last one
            yield return new(@"
int m = 3;                              // LINE 2
while (m > 0)                           // LINE 3
{                                       // LINE 4
    m -= 1;                             // LINE 5
}                                       // LINE 6
int done = m;                           // LINE 7
", "m", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "m=3", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "m=3", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "m=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "m=2", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "m=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "m=1", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "m=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "m=0", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_While_Basic" };

            // do-while: stop on "do" before the loop, then on the "while (...)" line before each condition check
            yield return new(@"
int m = 3;                              // LINE 2
do                                      // LINE 3
{                                       // LINE 4
    m -= 1;                             // LINE 5
} while (m > 0);                        // LINE 6
int done = m;                           // LINE 7
", "m", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "m=3", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "m=3", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "m=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "m=2", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "m=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "m=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "m=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "m=0", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_DoWhile_Basic" };

            // for: body without braces, on its own line and on the loop line
            yield return new(@"
int a = 0;                              // LINE 2
for (int i = 0; i < 2; i++)             // LINE 3
    a += i;                             // LINE 4
int b = 0;                              // LINE 5
for (int j = 0; j < 2; j++) b += j;     // LINE 6
int done = a + b;                       // LINE 7
", "i j a b", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "a=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 a=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 a=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=1 a=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 a=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "a=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=0 a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=0 a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=1 a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=1 a=1 b=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "a=1 b=1", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_No_Braces" };

            // foreach: body without braces, on its own line and on the loop line
            yield return new(@"
int a = 0;                              // LINE 2
foreach (int i in new[] { 0, 1 })       // LINE 3
    a += i;                             // LINE 4
int b = 0;                              // LINE 5
foreach (int j in new[] { 0, 1 }) b += j;// LINE 6
int done = a + b;                       // LINE 7
", "i j a b", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "a=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 a=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 a=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=1 a=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 a=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "a=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=0 a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=0 a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=1 a=1 b=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "j=1 a=1 b=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "a=1 b=1", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_ForEach_No_Braces" };

            // for in for (RH-89539): one stop on the inner loop line when entering it, not two
            yield return new(@"
int count = 0;                          // LINE 2
for (int i = 0; i < 2; i++)             // LINE 3
{                                       // LINE 4
    for (int j = 0; j < 2; j++)         // LINE 5
    {                                   // LINE 6
        count += 1;                     // LINE 7
    }                                   // LINE 8
}                                       // LINE 9
int done = count;                       // LINE 10
", "i j count", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 count=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 j=0 count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=0 count=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 j=1 count=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=1 count=2", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 count=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 j=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=0 count=3", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 j=1 count=3", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=1 count=4", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 count=4", DebugAction.StepOver),
                new (10, ExecEvent.Line, "count=4", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Nested" };

            // foreach in foreach: one stop on the inner loop line when entering it, not two
            yield return new(@"
int count = 0;                          // LINE 2
foreach (int i in new[] { 0, 1 })       // LINE 3
{                                       // LINE 4
    foreach (int j in new[] { 0, 1 })   // LINE 5
    {                                   // LINE 6
        count += 1;                     // LINE 7
    }                                   // LINE 8
}                                       // LINE 9
int done = count;                       // LINE 10
", "i j count", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 count=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 j=0 count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=0 count=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 j=1 count=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=1 count=2", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 count=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 j=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=0 count=3", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 j=1 count=3", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=1 count=4", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 count=4", DebugAction.StepOver),
                new (10, ExecEvent.Line, "count=4", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_ForEach_Nested" };

            // for in foreach: mixed loop kinds behave the same as same-kind nesting
            yield return new(@"
int count = 0;                          // LINE 2
foreach (int i in new[] { 0, 1 })       // LINE 3
{                                       // LINE 4
    for (int j = 0; j < 2; j++)         // LINE 5
    {                                   // LINE 6
        count += 1;                     // LINE 7
    }                                   // LINE 8
}                                       // LINE 9
int done = count;                       // LINE 10
", "i j count", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 count=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 j=0 count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=0 count=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 j=1 count=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=1 count=2", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 count=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 j=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=0 count=3", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 j=1 count=3", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=1 count=4", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 count=4", DebugAction.StepOver),
                new (10, ExecEvent.Line, "count=4", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_In_ForEach" };

            // while in for: inner while stops once on entry and once after its last check
            yield return new(@"
int count = 0;                          // LINE 2
for (int i = 0; i < 2; i++)             // LINE 3
{                                       // LINE 4
    int k = 0;                          // LINE 5
    while (k < 2)                       // LINE 6
    {                                   // LINE 7
        k += 1;                         // LINE 8
    }                                   // LINE 9
    count += k;                         // LINE 10
}                                       // LINE 11
int done = count;                       // LINE 12
", "i k count", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "count=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 count=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 k=0 count=0", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=0 k=0 count=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 k=1 count=0", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=0 k=1 count=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 k=2 count=0", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=0 k=2 count=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 count=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 count=2", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 k=0 count=2", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=1 k=0 count=2", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 k=1 count=2", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=1 k=1 count=2", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 k=2 count=2", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=1 k=2 count=2", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 count=4", DebugAction.StepOver),
                new (12, ExecEvent.Line, "count=4", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_While_In_For" };

            // for: continue still stops on the loop line, break goes straight past it
            yield return new(@"
int sum = 0;                            // LINE 2
for (int i = 0; i < 5; i++)             // LINE 3
{                                       // LINE 4
    if (i == 1)                         // LINE 5
        continue;                       // LINE 6
    if (i == 3)                         // LINE 7
        break;                          // LINE 8
    sum += i;                           // LINE 9
}                                       // LINE 10
int done = sum;                         // LINE 11
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=2 sum=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new (11, ExecEvent.Line, "sum=2", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Break_Continue" };

            // foreach: continue still stops on the loop line, break goes straight past it
            yield return new(@"
int sum = 0;                            // LINE 2
foreach (int i in new[] { 0, 1, 2, 3, 4 })// LINE 3
{                                       // LINE 4
    if (i == 1)                         // LINE 5
        continue;                       // LINE 6
    if (i == 3)                         // LINE 7
        break;                          // LINE 8
    sum += i;                           // LINE 9
}                                       // LINE 10
int done = sum;                         // LINE 11
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=2 sum=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new (11, ExecEvent.Line, "sum=2", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_ForEach_Break_Continue" };

            // while: continue still stops on the loop line, break goes straight past it
            yield return new(@"
int sum = 0;                            // LINE 2
int i = -1;                             // LINE 3
while (i < 4)                           // LINE 4
{                                       // LINE 5
    i += 1;                             // LINE 6
    if (i == 1)                         // LINE 7
        continue;                       // LINE 8
    if (i == 3)                         // LINE 9
        break;                          // LINE 10
    sum += i;                           // LINE 11
}                                       // LINE 12
int done = sum;                         // LINE 13
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=-1 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=-1 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new (11, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new (11, ExecEvent.Line, "i=2 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=2 sum=2", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=2 sum=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
                new (13, ExecEvent.Line, "i=3 sum=2", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_While_Break_Continue" };

            // do-while: continue still stops on the "while (...)" line
            yield return new(@"
int sum = 0;                            // LINE 2
int i = 0;                              // LINE 3
do                                      // LINE 4
{                                       // LINE 5
    i += 1;                             // LINE 6
    if (i == 2)                         // LINE 7
        continue;                       // LINE 8
    sum += i;                           // LINE 9
} while (i < 3);                        // LINE 10
int done = sum;                         // LINE 11
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "i=3 sum=1", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=3 sum=1", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=3 sum=4", DebugAction.StepOver),
                new (11, ExecEvent.Line, "i=3 sum=4", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_DoWhile_Continue" };

            // loops whose body never runs: one stop on the loop line, then the next line
            yield return new(@"
int n = 0;                              // LINE 2
for (int i = 0; i < n; i++)             // LINE 3
{                                       // LINE 4
    n += 1;                             // LINE 5
}                                       // LINE 6
foreach (int k in new int[0])           // LINE 7
{                                       // LINE 8
    n += 1;                             // LINE 9
}                                       // LINE 10
while (n > 0)                           // LINE 11
{                                       // LINE 12
    n -= 1;                             // LINE 13
}                                       // LINE 14
int done = n;                           // LINE 15
", "i k n", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "n=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "n=0", DebugAction.StepOver),
                new (11, ExecEvent.Line, "n=0", DebugAction.StepOver),
                new (15, ExecEvent.Line, "n=0", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_Loops_Zero_Passes" };

            // for that reuses a variable declared before it: loop line shows the value before the step
            yield return new(@"
int i = 0;                              // LINE 2
int sum = 0;                            // LINE 3
for (i = 0; i < 3; i++)                 // LINE 4
{                                       // LINE 5
    sum += i;                           // LINE 6
}                                       // LINE 7
int done = i;                           // LINE 8
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=2 sum=3", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=3 sum=3", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Outer_Variable" };

            // for that reuses a variable declared without a value (int i;): i shows once it has a value
            yield return new(@"
int i;                                  // LINE 2
int sum = 0;                            // LINE 3
for (i = 0; i < 3; i++)                 // LINE 4
{                                       // LINE 5
    sum += i;                           // LINE 6
}                                       // LINE 7
int done = sum;                         // LINE 8
", "i sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "i=2 sum=1", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "i=2 sum=3", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "i=3 sum=3", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Outer_Unassigned" };

            // variable declared without a value shows only on lines where it has one
            yield return new(@"
int x;                                  // LINE 2
int y = 1;                              // LINE 3
if (y > 0)                              // LINE 4
    x = 2;                              // LINE 5
else                                    // LINE 6
    x = 3;                              // LINE 7
int done = x;                           // LINE 8
", "x y", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "y=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "y=1", DebugAction.StepOver),
                new ( 8, ExecEvent.Line, "x=2 y=1", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_Unassigned_Variable" };

            // variable declared without a value next to a local function: script still builds
            yield return new(@"
int x;                                  // LINE 2
int Get() { return 5; }                 // LINE 3
x = Get();                              // LINE 4
int done = x;                           // LINE 5
", "x", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 4, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "x=5", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_Unassigned_With_Local_Function" };

            // for with two loop variables: both show the values from the pass that just ended
            yield return new(@"
int sum = 0;                            // LINE 2
for (int i = 0, j = 10; i < 2; i++, j--)// LINE 3
{                                       // LINE 4
    sum += j;                           // LINE 5
}                                       // LINE 6
int done = sum;                         // LINE 7
", "i j sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=0 j=10 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=0 j=10 sum=10", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "i=1 j=9 sum=10", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "i=1 j=9 sum=19", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "sum=19", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Multi_Variable" };

            // for (;;) exited with break: loop line stops between passes, not after break
            yield return new(@"
int n = 0;                              // LINE 2
for (;;)                                // LINE 3
{                                       // LINE 4
    n += 1;                             // LINE 5
    if (n == 2)                         // LINE 6
        break;                          // LINE 7
}                                       // LINE 8
int done = n;                           // LINE 9
", "n", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "n=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "n=0", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "n=1", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "n=1", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "n=1", DebugAction.StepOver),
                new ( 6, ExecEvent.Line, "n=2", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "n=2", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "n=2", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_For_Infinite_Break" };

            // foreach (var (a, b) in ...): both variables behave like a normal foreach item
            yield return new(@"
int sum = 0;                            // LINE 2
foreach (var (a, b) in new[] { (1, 2), (3, 4) })// LINE 3
{                                       // LINE 4
    sum += a * b;                       // LINE 5
}                                       // LINE 6
int done = sum;                         // LINE 7
", "a b sum", new ExpectedPauseEventSlotsStep[]
            {
                new ( 2, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "a=1 b=2 sum=0", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "a=1 b=2 sum=2", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "a=3 b=4 sum=2", DebugAction.StepOver),
                new ( 3, ExecEvent.Line, "a=3 b=4 sum=14", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "sum=14", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_ForEach_Deconstruct" };

            // loops inside a function behave the same as top-level loops
            yield return new(@"
int Sum(int[] values)                   // LINE 2
{                                       // LINE 3
    int total = 0;                      // LINE 4
    foreach (int v in values)           // LINE 5
    {                                   // LINE 6
        total += v;                     // LINE 7
    }                                   // LINE 8
    for (int i = 0; i < 2; i++)         // LINE 9
    {                                   // LINE 10
        total += i;                     // LINE 11
    }                                   // LINE 12
    return total;                       // LINE 13
}                                       // LINE 14

int result = Sum(new[] { 4, 5 });       // LINE 16
", "v i total", new ExpectedPauseEventSlotsStep[]
            {
                new ( 4, ExecEvent.Line, "", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "total=0", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "v=4 total=0", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "v=4 total=4", DebugAction.StepOver),
                new ( 7, ExecEvent.Line, "v=5 total=4", DebugAction.StepOver),
                new ( 5, ExecEvent.Line, "v=5 total=9", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "total=9", DebugAction.StepOver),
                new (11, ExecEvent.Line, "i=0 total=9", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=0 total=9", DebugAction.StepOver),
                new (11, ExecEvent.Line, "i=1 total=9", DebugAction.StepOver),
                new ( 9, ExecEvent.Line, "i=1 total=10", DebugAction.StepOver),
                new (13, ExecEvent.Line, "total=10", DebugAction.StepOver),
                new (16, ExecEvent.Return, "", DebugAction.StepOver),
            })
            { TestName = "TestCSharp_DebugTracing_StepOver_LoopSlots_Loops_In_Function" };
        }

        [Test, TestCaseSource(nameof(GetStepOverLoopSlotsCases))]
        public void TestCSharp_DebugTracing_StepOver_LoopSlots(string source, string watch, ExpectedPauseEventSlotsStep[] actions)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85276
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89539
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);
            string[] watched = watch.Split(' ');

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventSlotsStep>();
            foreach (ExpectedPauseEventSlotsStep step in actions)
                controls.Add(step);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, actions[0].Line));
            controls.PauseOnStep += (ExpectedPauseEventSlotsStep step, ExecFrame frame) =>
            {
                // slots are only checked on line pauses
                string slots = ExecEvent.Line == frame.Event ? GetWatchedSlots(frame, watched) : string.Empty;
                bool pass = frame.Event == step.Event
                         && frame.Reference.Position.LineNumber == step.Line
                         && slots == step.Slots;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}: {step.Slots}] !! {frame.Event} [{frame.Reference.Position.LineNumber}: {slots}]");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        static string GetWatchedSlots(ExecFrame frame, string[] watched)
        {
            var values = new List<string>();
            foreach (string name in watched)
            {
                if (frame.GetSlots().FirstOrDefault(s => s.Id.Identifier == name) is ExecSlot slot
                      && slot.TryGetValue(out object value))
                {
                    values.Add($"{name}={value}");
                }
            }
            return string.Join(" ", values);
        }

        const string LOOPS_RUNSCRIPT_BODY = @"
public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int x, int y, ref object a)
    {
        int sum = 0;                        // LINE 9
        for (int i = 0; i < x; i++)         // LINE 10
        {
            sum += i;                       // LINE 12
        }
        foreach (int k in new[] { y, y })   // LINE 14
        {
            sum += k;                       // LINE 16
        }
        a = sum;                            // LINE 18
    }
}
";

        [Test]
        public void TestCSharp_DebugTracing_StepOver_LoopSlots_GH1ScriptInstance()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85276
            Code code = new Grasshopper1Script(@"// #! csharp
using System;
using Grasshopper.Kernel;
" + LOOPS_RUNSCRIPT_BODY).CreateCode();

            AssertRunScriptLoopSlots(code);
        }

        [Test]
        public void TestCSharp_DebugTracing_StepOver_LoopSlots_GH2ScriptInstance()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85276
            Code code = Grasshopper2_Tests_Utils.CreateCode(@"// #! csharp
using System;
using Grasshopper2.Components;
" + LOOPS_RUNSCRIPT_BODY);

            AssertRunScriptLoopSlots(code);
        }

        static void AssertRunScriptLoopSlots(Code code)
        {
            string[] watched = { "i", "k", "sum" };

            // run once so the script creates its instance, then debug RunScript on it the way grasshopper does
            code.DebugControls = new DebugContinueAllControls();
            var ctx = new DebugContext { Outputs = { [ScriptRunGroup.SCRIPTINSTANCE_VAR] = default } };
            code.Debug(ctx);
            object instance = ctx.Outputs.Get(ScriptRunGroup.SCRIPTINSTANCE_VAR);
            MethodInfo runScript = instance.GetType().GetMethod("RunScript", BindingFlags.Instance | BindingFlags.NonPublic);

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventSlotsStep>
            {
                new ( 9, ExecEvent.Line, "", DebugAction.StepOver),
                new (10, ExecEvent.Line, "sum=0", DebugAction.StepOver),
                new (12, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=0 sum=0", DebugAction.StepOver),
                new (12, ExecEvent.Line, "i=1 sum=0", DebugAction.StepOver),
                new (10, ExecEvent.Line, "i=1 sum=1", DebugAction.StepOver),
                new (14, ExecEvent.Line, "sum=1", DebugAction.StepOver),
                new (16, ExecEvent.Line, "k=5 sum=1", DebugAction.StepOver),
                new (14, ExecEvent.Line, "k=5 sum=6", DebugAction.StepOver),
                new (16, ExecEvent.Line, "k=5 sum=6", DebugAction.StepOver),
                new (14, ExecEvent.Line, "k=5 sum=11", DebugAction.StepOver),
                new (18, ExecEvent.Line, "sum=11", DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 9));
            controls.PauseOnStep += (ExpectedPauseEventSlotsStep step, ExecFrame frame) =>
            {
                string slots = ExecEvent.Line == frame.Event ? GetWatchedSlots(frame, watched) : string.Empty;
                bool pass = frame.Event == step.Event
                         && frame.Reference.Position.LineNumber == step.Line
                         && slots == step.Slots;
                if (!pass)
                    TestContext.Progress.WriteLine($"Expected: {step.Event} [{step.Line}: {step.Slots}] !! {frame.Event} [{frame.Reference.Position.LineNumber}: {slots}]");
                Assert.IsTrue(pass);
            };
            code.DebugControls = controls;

            object[] args = { 2, 5, null };
            using (DebugGroup g = code.DebugWith(new DebugContext()))
            {
                runScript.Invoke(instance, args);
            }

            Assert.AreEqual(11, args[2]);
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Handled()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error_inner()
{
    try                                             // LINE 5
    {
        throw new Exception(""Handled Error"");     // LINE 7
    }
    catch {}
}
void func_test_error()
{
    func_test_error_inner();                        // LINE 13
}
func_test_error();                                  // LINE 15
func_test_error();                                  // LINE 16
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (15, ExecEvent.Line, DebugAction.Continue),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 15));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Handled_PauseOnAny()
        {
            Assert.Ignore();
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error_inner()
{
    try                                             // LINE 5
    {
        throw new Exception(""Handled Error"");     // LINE 7
    }
    catch {}
}
void func_test_error()
{
    func_test_error_inner();                        // LINE 13
}
func_test_error();                                  // LINE 15
func_test_error();                                  // LINE 16
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (15, ExecEvent.Line, DebugAction.Continue),
                new ( 7, ExecEvent.Exception, DebugAction.Continue),
            };
            controls.SetPauseOnExceptionPolicy(DebugPauseOnExceptionPolicy.PauseOnAny);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 15));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test]
        public void TestCSharp_DebugTracing_StepIn_Exception_Handled()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error_inner()
{
    try                                             // LINE 5
    {
        throw new Exception(""Handled Error"");     // LINE 7
    }
    catch {}
}
void func_test_error()
{
    func_test_error_inner();                        // LINE 13
}
func_test_error();                                  // LINE 15
func_test_error();                                  // LINE 16
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (15, ExecEvent.Line, DebugAction.StepIn),
                new (13, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new (13, ExecEvent.Return, DebugAction.Stop),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 15));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        static IEnumerable<TestCaseData> GetDebugActionCases()
        {
            yield return new(DebugAction.Continue);
            yield return new(DebugAction.StepIn);
            yield return new(DebugAction.StepOut);
            yield return new(DebugAction.StepOver);
        }

        [Test, TestCaseSource(nameof(GetDebugActionCases))]
        public void TestCSharp_DebugTracing_StepIn_Exception_Handled_PauseOnAny(DebugAction action)
        {
            Assert.Ignore();
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error_inner()
{
    try                                             // LINE 5
    {
        throw new Exception(""Handled Error"");     // LINE 7
    }
    catch {}
}
void func_test_error()
{
    func_test_error_inner();                        // LINE 13
}
func_test_error();                                  // LINE 15
func_test_error();                                  // LINE 16
");


            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (15, ExecEvent.Line, DebugAction.StepIn),
                new (13, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Exception, action),
            };
            controls.SetPauseOnExceptionPolicy(DebugPauseOnExceptionPolicy.PauseOnAny);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 15));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test, TestCaseSource(nameof(GetDebugActionCases))]
        public void TestCSharp_DebugTracing_Exception_StepIn(DebugAction action)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error()
{
    throw new Exception(""Handled Error"");     // LINE 5
}
func_test_error();                              // LINE 7
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 7, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepOver),
                new ( 5, ExecEvent.Exception, action),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 7));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;

            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test, TestCaseSource(nameof(GetDebugActionCases))]
        public void TestCSharp_DebugTracing_Exception_StepOver(DebugAction action)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error()
{
    throw new Exception(""Handled Error"");     // LINE 5
}
func_test_error();                              // LINE 7
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 5, ExecEvent.Exception, action),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 7));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;

            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        static IEnumerable<TestCaseData> GetDebugTracingExceptionForLoopCases()
        {
            foreach (DebugAction action in GetDebugActionCases().Select(da => (DebugAction)da.Arguments[0]))
                yield return new(@"
using Rhino.Runtime.Code.Execution;

int total = 0;
for(int i =0; i < 3; i++) {                 // LINE 5
    total += i;                             // LINE 6
    throw new ExecuteException(""EX"");     // LINE 7
}
", new ExpectedPauseEventStep[]
                {
                new ( 5, ExecEvent.Line, DebugAction.StepOver),
                new ( 6, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Exception, action),
                })
                { TestName = nameof(TestCSharp_DebugTracing_Exception_ForLoop) + $"_Compact_{action}" };

            foreach (DebugAction action in GetDebugActionCases().Select(da => (DebugAction)da.Arguments[0]))
                yield return new(@"
using Rhino.Runtime.Code.Execution;

int total = 0;
for(int i =0; i < 3; i++)                   // LINE 5
{
    total += i;                             // LINE 7
    throw new ExecuteException(""EX"");     // LINE 8
}
", new ExpectedPauseEventStep[]
                {
                new ( 5, ExecEvent.Line, DebugAction.StepOver),
                new ( 7, ExecEvent.Line, DebugAction.StepOver),
                new ( 8, ExecEvent.Line, DebugAction.StepOver),
                new ( 8, ExecEvent.Exception, action),
                })
                { TestName = nameof(TestCSharp_DebugTracing_Exception_ForLoop) + $"_Expanded_{action}" };
        }

        [Test, TestCaseSource(nameof(GetDebugTracingExceptionForLoopCases))]
        public void TestCSharp_DebugTracing_Exception_ForLoop(string source, ExpectedPauseEventStep[] actions)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(source);

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>();
            foreach (ExpectedPauseEventStep step in actions)
                controls.Add(step);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 5));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;

            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test, TestCaseSource(nameof(GetDebugActionCases))]
        public void TestCSharp_DebugTracing_Exception_StepIn_DoNotPauseOnException(DebugAction action)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error()
{
    throw new Exception(""Handled Error"");     // LINE 5
}
func_test_error();                              // LINE 7
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 7, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, action),
            };
            controls.SetPauseOnExceptionPolicy(DebugPauseOnExceptionPolicy.PauseOnNone);
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 7));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;

            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        // RH-99666: handled exception must not stop debugger from pausing on later breakpoints
        static readonly string s_csharpExceptionHandledScript = @"
using System;
static void FirstFunction()
{
    Console.WriteLine(""Start of FirstFunction"");     // LINE 5
    throw new Exception(""First Problem"");             // LINE / EXCEPTION 6
}
static void SecondFunction()
{
    Console.WriteLine(""Start of SecondFunction"");    // LINE 10
    throw new Exception(""Second Problem"");            // LINE / EXCEPTION 11
}
try
{
    FirstFunction();
}
catch (Exception error)
{
    Console.WriteLine($""FirstFunction run: {error.Message}"");
}
try
{
    SecondFunction();
}
catch (Exception error)
{
    Console.WriteLine($""SecondFunction run: {error.Message}"");
}
";

        // SecondFunction exception is uncaught and escapes the run
        static readonly string s_csharpExceptionUncaughtScript = @"
using System;
static void FirstFunction()
{
    Console.WriteLine(""Start of FirstFunction"");     // LINE 5
    throw new Exception(""First Problem"");             // LINE / EXCEPTION 6
}
static void SecondFunction()
{
    Console.WriteLine(""Start of SecondFunction"");    // LINE 10
    throw new Exception(""Second Problem"");            // LINE / EXCEPTION 11
}
try
{
    FirstFunction();
}
catch (Exception error)
{
    Console.WriteLine($""FirstFunction run: {error.Message}"");
}
SecondFunction();
";

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Handled_Breakpoints_PauseOnNone()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s_csharpExceptionHandledScript);

            DebugWithExceptionPolicy(code, DebugPauseOnExceptionPolicy.PauseOnNone, new[] { 5, 10 },
                new(5, ExecEvent.Line, DebugAction.Continue),
                new(10, ExecEvent.Line, DebugAction.Continue)
            );
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Handled_Breakpoints_PauseOnUncaught()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s_csharpExceptionHandledScript);

            DebugWithExceptionPolicy(code, DebugPauseOnExceptionPolicy.PauseOnUncaught, new[] { 5, 10 },
                new(5, ExecEvent.Line, DebugAction.Continue),
                new(10, ExecEvent.Line, DebugAction.Continue)
            );
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Handled_Breakpoints_PauseOnAny()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s_csharpExceptionHandledScript);

            DebugWithExceptionPolicy(code, DebugPauseOnExceptionPolicy.PauseOnAny, new[] { 5, 10 },
                new(5, ExecEvent.Line, DebugAction.Continue),
                new(6, ExecEvent.Exception, DebugAction.Continue),
                new(10, ExecEvent.Line, DebugAction.Continue),
                new(11, ExecEvent.Exception, DebugAction.Continue)
            );
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Uncaught_Breakpoints_PauseOnNone()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s_csharpExceptionUncaughtScript);

            DebugWithExceptionPolicy(code, DebugPauseOnExceptionPolicy.PauseOnNone, new[] { 5, 10 },
                new(5, ExecEvent.Line, DebugAction.Continue),
                new(10, ExecEvent.Line, DebugAction.Continue)
            );
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Uncaught_Breakpoints_PauseOnUncaught()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s_csharpExceptionUncaughtScript);

            DebugWithExceptionPolicy(code, DebugPauseOnExceptionPolicy.PauseOnUncaught, new[] { 5, 10 },
                new(5, ExecEvent.Line, DebugAction.Continue),
                new(10, ExecEvent.Line, DebugAction.Continue),
                new(11, ExecEvent.Exception, DebugAction.Continue)
            );
        }

        [Test]
        public void TestCSharp_DebugTracing_Continue_Exception_Uncaught_Breakpoints_PauseOnAny()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99666
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s_csharpExceptionUncaughtScript);

            DebugWithExceptionPolicy(code, DebugPauseOnExceptionPolicy.PauseOnAny, new[] { 5, 10 },
                new(5, ExecEvent.Line, DebugAction.Continue),
                new(6, ExecEvent.Exception, DebugAction.Continue),
                new(10, ExecEvent.Line, DebugAction.Continue),
                new(11, ExecEvent.Exception, DebugAction.Continue)
            );
        }

        static void DebugWithExceptionPolicy(Code code, DebugPauseOnExceptionPolicy policy, int[] breakpoints, params ExpectedPauseEventStep[] steps)
        {
            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>();
            foreach (ExpectedPauseEventStep step in steps)
                controls.Add(step);

            controls.SetPauseOnExceptionPolicy(policy);
            foreach (int line in breakpoints)
                controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, line));

            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            try
            {
                code.Debug(new DebugContext());
            }
            catch (ExecuteException ex)
            {
                if (ex.InnerException is TestException te)
                    throw te;
            }
        }

        [Test]
        public void TestCSharp_DebugTracing_Exception_StopDebug()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
void func_test_error()
{
    throw new Exception(""Handled Error"");     // LINE 5
}
func_test_error();                              // LINE 7
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new ( 7, ExecEvent.Line, DebugAction.StepIn),
                new ( 5, ExecEvent.Line, DebugAction.StepOver),
                new ( 5, ExecEvent.Exception, DebugAction.Stop),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 7));
            controls.PauseOnStep += (ExpectedPauseEventStep step, ExecFrame frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;

            Assert.Throws<DebugStopException>(() => code.Debug(new DebugContext()));
        }

        static readonly Regex s_sourceIdFinder = new(@"\[Rhino.Runtime.Code.Execution.SourceFrameAttribute\((?<id>.+?)\)\]");
        static string GetDebugTracedSource(Code code)
        {
            // short trace calls, same as the editor 'open traced' command
            var context = new DebugContext
            {
                Options = {
                    ["csharp.tracer.format"] = "TRACE({2},{3});",
                    ["csharp.tracer.conditionFormat"] = "TRACE_COND({2},{3})",
                }
            };

            code.Text.TryGetTransformed(context, out string tracedSource);
            tracedSource = s_sourceIdFinder.Replace(tracedSource, "[ID($1)]");
            return tracedSource;
        }

        [Test]
        public void TestCSharp_DebugTraceInsert_ForLoop()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
int total = 0;
for(int i =0; i < 3; i++)
{
    total += i;
}");

            string tracedSource = GetDebugTracedSource(code);
            // TestContext.Progress.WriteLine(tracedSource.Replace("\"", "\"\""));
            Assert.AreEqual(@"
sealed class __RhinoCodeScript__{[ID(""Main()"")]
public void __RunScript__(Rhino.Runtime.Code.IThisCode __this__,Rhino.Runtime.Code.Execution.RunContext __context__){
TRACE(2,0);TRACE(2,1);int total = 0;
TRACE(3,1);for(int i =0; i < 3; TRACE(3,1),i++)
{
    TRACE(5,1);total += i;
}TRACE(3,2);
}
}

", tracedSource);
        }

        [Test]
        public void TestCSharp_DebugTraceInsert_ForLoop_Nested()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
int total = 0;
for(int i = 0; i < 3; i++)
    for (int j = 0; j < 2; j++)
        total += i + j;
");

            string tracedSource = GetDebugTracedSource(code);
            // TestContext.Progress.WriteLine(tracedSource.Replace("\"", "\"\""));
            Assert.AreEqual(@"
sealed class __RhinoCodeScript__{[ID(""Main()"")]
public void __RunScript__(Rhino.Runtime.Code.IThisCode __this__,Rhino.Runtime.Code.Execution.RunContext __context__){
TRACE(2,0);TRACE(2,1);int total = 0;
TRACE(3,1);for(int i = 0; i < 3; TRACE(3,1),i++)
{    TRACE(4,1);for (int j = 0; j < 2; TRACE(4,1),j++)
{        TRACE(5,1);total += i + j;
}}TRACE(3,2);
}
}

", tracedSource);
        }

        [Test]
        public void TestCSharp_DebugTraceInsert_ForLoop_Multi()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
int total = 0;
for(int i =0,j = 1; i < 3; i++, j++)
{
    total += i;
    total += j;
}");

            string tracedSource = GetDebugTracedSource(code);
            // TestContext.Progress.WriteLine(tracedSource.Replace("\"", "\"\""));
            Assert.AreEqual(@"
sealed class __RhinoCodeScript__{[ID(""Main()"")]
public void __RunScript__(Rhino.Runtime.Code.IThisCode __this__,Rhino.Runtime.Code.Execution.RunContext __context__){
TRACE(2,0);TRACE(2,1);int total = 0;
TRACE(3,1);for(int i =0,j = 1; i < 3; TRACE(3,1),i++, j++)
{
    TRACE(5,1);total += i;
    TRACE(6,1);total += j;
}TRACE(3,2);
}
}

", tracedSource);
        }

        [Test]
        public void TestCSharp_DebugTraceInsert_ForEachLoop()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3))
{
    total += i;
}
int f = total;");

            string tracedSource = GetDebugTracedSource(code);
            // TestContext.Progress.WriteLine(tracedSource.Replace("\"", "\"\""));
            Assert.AreEqual(@"
using System;
using System.Linq;

sealed class __RhinoCodeScript__{[ID(""Main()"")]
public void __RunScript__(Rhino.Runtime.Code.IThisCode __this__,Rhino.Runtime.Code.Execution.RunContext __context__){
TRACE(5,0);TRACE(5,1);int total = 0;
TRACE(6,1);{object __roslynloopcache__i__ = default;bool __roslynloopstop__0__ = false;foreach (int i in Enumerable.Range(0, 3))
{
__roslynloopcache__i__ = __roslynloopcache__i__ ?? i;if(__roslynloopstop__0__)TRACE(6,1);__roslynloopstop__0__ = true;__roslynloopcache__i__ = i;    TRACE(8,1);total += i;
}if(__roslynloopstop__0__)TRACE(6,1);}TRACE(10,1);int f = total;TRACE(10,2);
}
}

", tracedSource);
        }

        [Test]
        public void TestCSharp_DebugTraceInsert_ForEachLoop_Nested()
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using System.Linq;

int total = 0;
foreach (int i in Enumerable.Range(0, 3))
    foreach (int j in Enumerable.Range(0, 3))
        total += i + j;
");

            string tracedSource = GetDebugTracedSource(code);
            // TestContext.Progress.WriteLine(tracedSource.Replace("\"", "\"\""));
            Assert.AreEqual(@"
using System;
using System.Linq;

sealed class __RhinoCodeScript__{[ID(""Main()"")]
public void __RunScript__(Rhino.Runtime.Code.IThisCode __this__,Rhino.Runtime.Code.Execution.RunContext __context__){
TRACE(5,0);TRACE(5,1);int total = 0;
TRACE(6,1);{object __roslynloopcache__i__ = default;bool __roslynloopstop__0__ = false;foreach (int i in Enumerable.Range(0, 3))
{__roslynloopcache__i__ = __roslynloopcache__i__ ?? i;if(__roslynloopstop__0__)TRACE(6,1);__roslynloopstop__0__ = true;__roslynloopcache__i__ = i;    TRACE(7,1);{object __roslynloopcache__j__ = default;bool __roslynloopstop__1__ = false;foreach (int j in Enumerable.Range(0, 3))
{__roslynloopcache__j__ = __roslynloopcache__j__ ?? j;if(__roslynloopstop__1__)TRACE(7,1);__roslynloopstop__1__ = true;__roslynloopcache__j__ = j;        TRACE(8,1);total += i + j;
}if(__roslynloopstop__1__)TRACE(7,1);}}if(__roslynloopstop__0__)TRACE(6,1);}TRACE(6,2);
}
}

", tracedSource);
        }

        [Test]
        public void TestCSharp_Complete_NoProgram()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.False(names.Contains("Program"));
            Assert.False(names.Contains("string[] args"));
        }

        [Test]
        public void TestCSharp_Complete_Methods()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

Plane p;

p.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            HashSet<CompletionKind> kinds = completions.Select(c => c.Kind).ToHashSet();

            Assert.True(kinds.Contains(CompletionKind.Method));
        }

        [Test]
        public void TestCSharp_Complete_NoMethods()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            HashSet<CompletionKind> kinds = completions.Select(c => c.Kind).ToHashSet();

            Assert.False(kinds.Contains(CompletionKind.Method));
        }

        [Test]
        public void TestCSharp_Complete_NoComment()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;
// some comment (leading trivia)
Line m = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
// some other comment after (trailing trivia)
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c = completions[0];
            Assert.AreEqual("Line", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_InString()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp

string f = @""
using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NoAnalytics()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.False(names.Contains("Analytics"));
        }

        [Test]
        public void TestCSharp_Complete_Directive()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
#";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.AreEqual(8, completions.Length);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("define", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[1];
            Assert.AreEqual("undef", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("region", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[3];
            Assert.AreEqual("endregion", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[4];
            Assert.AreEqual("if", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[5];
            Assert.AreEqual("elif", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[6];
            Assert.AreEqual("else", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[7];
            Assert.AreEqual("endif", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Usings_First()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(CompletionKind.Module, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Usings_Order()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.GreaterOrEqual(completions.Length, 7);

            Assert.AreEqual(nameof(System), names.ElementAt(0));
            Assert.AreEqual(nameof(Rhino), names.ElementAt(1));
            Assert.AreEqual(nameof(Grasshopper), names.ElementAt(2));
            Assert.AreEqual(nameof(GH_IO), names.ElementAt(3));
            Assert.AreEqual("Eto", names.ElementAt(4));
            Assert.AreEqual(nameof(RhinoCodePlatform), names.ElementAt(5));
            Assert.AreEqual(nameof(Microsoft), names.ElementAt(6));
        }

        [Test]
        public void TestCSharp_Complete_Usings_Excluded()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.False(names.Contains("Clipper"));
            Assert.False(names.Contains("ClipperLib"));
            Assert.False(names.Contains("Mono"));
            Assert.False(names.Contains("MonoMac"));
            Assert.False(names.Contains("MonomacTestConversion"));
            Assert.False(names.Contains("Internal"));
        }

        [Test]
        public void TestCSharp_Complete_Usings_Nested_L1()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86661
            string s = @"// #! csharp
using System.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.GreaterOrEqual(completions.Length, 6);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(System.Collections), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[1];
            Assert.AreEqual(nameof(System.Drawing), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[2];
            Assert.AreEqual(nameof(System.Linq), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[3];
            Assert.AreEqual(nameof(System.IO), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[4];
            Assert.AreEqual(nameof(System.Numerics), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[5];
            Assert.AreEqual(nameof(System.Threading), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            Assert.True(names.Contains("Diagnostics"));
            Assert.True(names.Contains("CodeDom"));
        }

        [Test]
        public void TestCSharp_Complete_Usings_Nested_L2()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86661
            string s = @"// #! csharp
using System.Collections.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.GreaterOrEqual(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(System.Collections.Generic), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[1];
            Assert.AreEqual(nameof(System.Collections.Concurrent), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Usings_Nested_L2_Rhino()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86661
            string s = @"// #! csharp
using Rhino.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.GreaterOrEqual(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(Rhino.Geometry), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[1];
            Assert.AreEqual(nameof(Rhino.Commands), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[2];
            Assert.AreEqual(nameof(Rhino.Input), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[3];
            Assert.AreEqual(nameof(Rhino.NodeInCode), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions[4];
            Assert.AreEqual(nameof(Rhino.Display), c.Text);
            Assert.AreEqual(CompletionKind.Module, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Usings_OnlyNamespaces()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;
using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.True(completions.All(c => c.Kind == CompletionKind.Module));
        }

        [Test]
        public void TestCSharp_Complete_Usings_Imported()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
# r ""Galapagos.dll""
# r ""KangarooSolver.dll""
using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.True(completions.All(c => c.Kind == CompletionKind.Module));

            CompletionInfo c;

            c = completions.First(c => c.Text == "Galapagos");
            c = completions.First(c => c.Text == "KangarooSolver");
        }

        static IEnumerable<TestCaseData> GetUsingsOnlyImportedCases()
        {
            yield return new(@"// #! csharp
using Rhino.Geometry;
")
            { TestName = nameof(TestCSharp_Complete_Usings_OnlyImported) + $"_Column1" };

            yield return new(@"// #! csharp
using Rhino.Geometry;
 ")
            { TestName = nameof(TestCSharp_Complete_Usings_OnlyImported) + $"_Column2" };
        }

        [Test, TestCaseSource(nameof(GetUsingsOnlyImportedCases))]
        public void TestCSharp_Complete_Usings_OnlyImported(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(completions);

            Assert.Contains("Arc", names);
            Assert.Contains("ArcCurve", names);

            Assert.Contains("if", names);
            Assert.Contains("foreach", names);
            Assert.Contains("while", names);

            Assert.False(names.Contains("Action"));
            Assert.False(names.Contains("Console"));
        }

        static IEnumerable<TestCaseData> GetCompleteObjectCreationCases()
        {
            yield return new(@"// #! csharp
using Rhino.Geometry;
Line m = new ", "Line", CompletionKind.Struct)
            { TestName = nameof(TestCSharp_Complete_ObjectCreation_One) + $"_OneAssignment" };

            yield return new(@"// #! csharp
using Rhino.Geometry;
int f = 12; Line m = new ", "Line", CompletionKind.Struct)
            { TestName = nameof(TestCSharp_Complete_ObjectCreation_One) + $"_TwoAssignments" };

            yield return new(@"// #! csharp
using Rhino.Geometry;
System.Console.Write(); Line m = new ", "Line", CompletionKind.Struct)
            { TestName = nameof(TestCSharp_Complete_ObjectCreation_One) + $"_CallAndOneAssignment" };

            yield return new(@"// #! csharp
using Rhino.Geometry;
Plane p = new ", "Plane", CompletionKind.Struct)
            { TestName = nameof(TestCSharp_Complete_ObjectCreation_One) + $"_OneAssignment_Plane" };
        }

        [Test, TestCaseSource(nameof(GetCompleteObjectCreationCases))]
        public void TestCSharp_Complete_ObjectCreation_One(string s, string expectedText, CompletionKind expectedKind)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c = completions[0];
            Assert.AreEqual(expectedText, c.Text);
            Assert.AreEqual(expectedKind, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_NotImported_List()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;
List<int> f = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.False(completions.Select(c => c.Text).Contains("List"));
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_Imported_List()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Collections.Generic;
using Rhino.Geometry;
List<int> f = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c = completions[0];
            Assert.AreEqual("List<T>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("List", c.CommitText);
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_Imported_IList()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            string s = @"// #! csharp
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
IList t = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 5);

            // only the types that new can create there are offered, so not the abstract CollectionBase
            string[] names = completions.Select(c => c.Text).ToArray();
            Assert.False(names.Contains(nameof(System.Collections.CollectionBase)));

            CompletionInfo c;
            int index = 0;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.ArrayList), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Interpolator), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("List<T>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("List", c.CommitText);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Polyline), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_Imported_IList_NET9_0()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            string s = @"// #! csharp
// net9.0
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
IList t = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 5);

            // only the types that new can create there are offered, so not the abstract CollectionBase
            string[] names = completions.Select(c => c.Text).ToArray();
            Assert.False(names.Contains(nameof(System.Collections.CollectionBase)));

            CompletionInfo c;
            int index = 0;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.ArrayList), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Interpolator), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("List<T>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("List", c.CommitText);
            index++;

            c = completions[index];
            Assert.AreEqual("OrderedDictionary<TKey, TValue>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Polyline), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_Imported_Var()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            string s = @"// #! csharp
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
var m = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "BitArray");
            Assert.AreEqual(nameof(System.Collections.BitArray), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(System.Collections.BitArray), c.CommitText);

            // new creates the KeyValuePair<TKey, TValue> struct; the static class KeyValuePair cannot be created
            string[] names = completions.Select(c => c.Text).ToArray();
            Assert.False(names.Contains(nameof(System.Collections.Generic.KeyValuePair)));

            c = completions.First(c => c.Text == "KeyValuePair<TKey, TValue>");
            Assert.AreEqual("KeyValuePair<TKey, TValue>", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual(nameof(System.Collections.Generic.KeyValuePair), c.CommitText);

            c = completions.First(c => c.Text == "ArcCurve");
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.CommitText);
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_AcceptedKinds()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
var m = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            CompletionKind[] kinds = completions.Select(c => c.Kind).ToHashSet().ToArray();

            Assert.Contains(CompletionKind.Class, kinds);
            Assert.Contains(CompletionKind.Struct, kinds);
            Assert.Contains(CompletionKind.Module, kinds);

            Assert.False(kinds.Contains(CompletionKind.Method));
            Assert.False(kinds.Contains(CompletionKind.Interface));
            Assert.False(kinds.Contains(CompletionKind.Enum));
            Assert.False(kinds.Contains(CompletionKind.Constant));
            Assert.False(kinds.Contains(CompletionKind.Variable));
            Assert.False(kinds.Contains(CompletionKind.Value));
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_LocalClass()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
class D {}
var m = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions.First(c => c.Text == "D");
            Assert.AreEqual(CompletionKind.Class, c.Kind);

            c = completions.First(c => c.Text == "Rhino");
            Assert.AreEqual(CompletionKind.Module, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_ObjectCreation_LocalFunction_Void()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            string s = @"// #! csharp
void Jack() {}
var m = new J";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            string[] names = completions.Select(c => c.Text).ToArray();

            // a type goes after new, so neither the local function nor the join keyword is offered
            Assert.False(names.Contains("Jack"));
            Assert.False(names.Contains("join"));
        }

        [Test]
        public void TestCSharp_Complete_ClassDerive()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Input;
class D : ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions.First(c => c.Text == "Rhino");
            Assert.AreEqual(CompletionKind.Module, c.Kind);

            c = completions.First(c => c.Text == "RhinoGet");
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Bool()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
bool k;
void Test() {}
k = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 9);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("false", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[1];
            Assert.AreEqual("true", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("bool", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Imported_IList()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
IList t = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 9);

            CompletionInfo c;
            int index = 0;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.CollectionBase), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.ArrayList), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.IList), c.Text);
            Assert.AreEqual(CompletionKind.Interface, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.IList) + "<T>", c.Text);
            Assert.AreEqual(CompletionKind.Interface, c.Kind);
            Assert.AreEqual(nameof(System.Collections.IList), c.CommitText);
            index++;

            c = completions[index];
            Assert.AreEqual("List<T>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("List", c.CommitText);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Polyline), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Interpolator), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Imported_IList_NET9_0()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
// net9.0
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
IList t = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 9);

            CompletionInfo c;
            int index = 0;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.CollectionBase), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.ArrayList), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.IList), c.Text);
            Assert.AreEqual(CompletionKind.Interface, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(System.Collections.IList) + "<T>", c.Text);
            Assert.AreEqual(CompletionKind.Interface, c.Kind);
            Assert.AreEqual(nameof(System.Collections.IList), c.CommitText);
            index++;

            c = completions[index];
            Assert.AreEqual("OrderedDictionary<TKey, TValue>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("List<T>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("List", c.CommitText);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Polyline), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual(nameof(Rhino.Geometry.Interpolator), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
            index++;

            c = completions[index];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Imported_ImmutableDictionary()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Collections.Immutable;
using Rhino.Geometry;
ImmutableDictionary<int, int> d = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 4);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(System.Collections.Immutable.ImmutableDictionary), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(System.Collections.Immutable.ImmutableDictionary), c.CommitText);

            c = completions[1];
            Assert.AreEqual(nameof(System.Collections.Immutable.ImmutableDictionary) + "<TKey, TValue>", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(System.Collections.Immutable.ImmutableDictionary), c.CommitText);

            c = completions[2];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[3];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Imported_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
Continuity c = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 14);

            string n;
            CompletionInfo c;

            n = nameof(Rhino.Geometry.Continuity);
            c = completions[0];
            Assert.AreEqual(n, c.Text);
            Assert.AreEqual(CompletionKind.Enum, c.Kind);
            Assert.AreEqual(n, c.CommitText);

            n = nameof(Rhino.Geometry.Continuity) + '.' + nameof(Rhino.Geometry.Continuity.C1_continuous);
            c = completions.First(c => c.Text == n);
            Assert.AreEqual(n, c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(n, c.CommitText);

            n = nameof(Rhino.Geometry.Continuity) + '.' + nameof(Rhino.Geometry.Continuity.C2_locus_continuous);
            c = completions.First(c => c.Text == n);
            Assert.AreEqual(n, c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(n, c.CommitText);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_FieldDeclaration()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

class MyClass
{
    Plane a =";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 3);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(Rhino.Geometry.Plane), c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual(nameof(Rhino.Geometry.Plane), c.CommitText);

            c = completions[1];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_PropertyDeclaration()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

class MyClass
{
    public ArcCurve M { get; set; }  = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 3);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.CommitText);

            c = completions[1];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Using()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

using(ArcCurve f = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 3);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.CommitText);

            c = completions[1];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Detect()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

ArcCurve m;

m = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.CommitText);

            c = completions[1];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Detect_Qualified()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

Rhino.Geometry.ArcCurve m;

m = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual(nameof(Rhino.Geometry.ArcCurve), c.CommitText);

            c = completions[1];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_Array()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-101322
            // the array type of an existing name is not found by name, and threw
            string s = @"// #! csharp
using System;

int[] a = { 1 };
int[] b = { 2 };

a = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.Contains("b", names);
            Assert.IsFalse(names.Contains("a"));
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_Nullable()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-101322
            string s = @"// #! csharp
using System;

int? n = null;
int? m = 1;

n = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.Contains("m", names);
            Assert.IsFalse(names.Contains("n"));
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_ScriptType()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-101322
            // a type declared in the script is written out as global::Foo, which is not found by name
            string s = @"// #! csharp
using System;

Foo f = new Foo();
Foo g = null;

f = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"

class Foo { }
");

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.Contains("g", names);
            Assert.IsFalse(names.Contains("f"));
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_NoUsing()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-101322
            // without 'using System', double is not found as Double by name
            string s = @"// #! csharp
double d = 0;
double e = 1;

d = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.Contains("e", names);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_Bool()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-101322
            // nothing typed after an existing bool: true and false only
            string s = @"// #! csharp
using System;

bool flag = true;

flag = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            string[] names = CompleteAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.AreEqual(2, names.Length);
            Assert.Contains("true", names);
            Assert.Contains("false", names);
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_New()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            // after "new" on an existing name, the types that fit its type, as for a declaration
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Curve c = null;

c = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.Contains("NurbsCurve", names);
            Assert.Contains("LineCurve", names);
            Assert.IsFalse(names.Contains("Curve"));
            Assert.IsFalse(names.Contains("Brep"));
            Assert.IsFalse(names.Contains("Plane"));
        }

        [Test]
        public void TestCSharp_Complete_Assignment_Existing_New_First()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            // the existing name's own type comes first
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Plane pl = Plane.WorldXY;

pl = new ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);
            Assert.AreEqual("Plane", completions[0].Text);
        }

        [Test]
        public void TestCSharp_Complete_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Collections;
using System.Collections.Generic;
using Rhino.Geometry;
Continuity c = Continuity.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.AreEqual(13, completions.Length);
        }

        [Test]
        public void TestCSharp_Complete_AbstractType_ObjectDeclaration()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;
System.Drawing.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c = completions.First(c => c.Text == "Brush");
            Assert.AreEqual("Brush", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_AbstractType_ObjectAssignment()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System.Drawing;
using Rhino.Geometry;
System.Drawing.Brush b = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            CompletionInfo c = completions.First(c => c.Text == "Brush");
            Assert.AreEqual("Brush", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        static IEnumerable<TestCaseData> GetCompleteKeywordsCases()
        {
            yield return new(@"// #! csharp
using Rhino.Geometry;
")
            { TestName = nameof(TestCSharp_Complete_Keywords) + "_Any" };

            yield return new(@"// #! csharp
using Rhino.Geometry;

class D {
    public void Test()
    {
        ")
            { TestName = nameof(TestCSharp_Complete_Keywords) + "_Class" };
        }

        [Test, TestCaseSource(nameof(GetCompleteKeywordsCases))]
        public void TestCSharp_Complete_Keywords(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c;

            // only the keywords that fit at the start of a statement are offered
            c = completions.First(c => c.Text == "if");
            Assert.AreEqual("if", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.Text == "var");
            Assert.AreEqual("var", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.Text == "return");
            Assert.AreEqual("return", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.Text == "while");
            Assert.AreEqual("while", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            // catch only follows a try block, and unmanaged is a generic constraint
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.False(names.Contains("catch"));
            Assert.False(names.Contains("unmanaged"));
        }

        [Test]
        public void TestCSharp_Complete_Keywords_Method()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-100116
            // this and yield fit at the start of a statement in a method, not at the top level of a script
            string s = @"// #! csharp
using Rhino.Geometry;

class D {
    public void Test()
    {
        ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions.First(c => c.Text == "this");
            Assert.AreEqual("this", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.Text == "yield");
            Assert.AreEqual("yield", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        static IEnumerable<TestCaseData> GetCompleteNotKeywordsCases()
        {
            yield return new(@"// #! csharp
using ")
            { TestName = nameof(TestCSharp_Complete_NoKeywords) + "_Using" };

            yield return new(@"// #! csharp
using Rhino.Geometry;

Plane p = new ")
            { TestName = nameof(TestCSharp_Complete_NoKeywords) + "_ObjectCreation" };
        }

        [Test, TestCaseSource(nameof(GetCompleteNotKeywordsCases))]
        public void TestCSharp_Complete_NoKeywords(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            Assert.False(names.Contains("this"));
            Assert.False(names.Contains("catch"));
            Assert.False(names.Contains("unmanaged"));
            Assert.False(names.Contains("yield"));
        }

        static IEnumerable<TestCaseData> GetCompleteTrueFalseCases()
        {
            yield return new(@"// #! csharp
using System;
bool f = ")
            { TestName = nameof(TestCSharp_Complete_TrueFalse) + "_UsingSystem" };

            yield return new(@"// #! csharp
bool f = ")
            { TestName = nameof(TestCSharp_Complete_TrueFalse) + "_NoUsings" };
        }

        [Test, TestCaseSource(nameof(GetCompleteTrueFalseCases))]
        public void TestCSharp_Complete_TrueFalse(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.GreaterOrEqual(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("false", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[1];
            Assert.AreEqual("true", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Locals_Variables()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

Plane p;

";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "p");
            Assert.AreEqual("p", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Locals_Arguments()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;

Plane p;

void Test(int argument)
{
    ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "argument");
            Assert.AreEqual("argument", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Local_Functions()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
void Test() {}

";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "Test");
            Assert.AreEqual(CompletionKind.Function, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Local_Functions_NotInMembers()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
void Test() {}

int m;

m.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);
            Assert.False(completions.Select(c => c.Text).Contains("Test"));
        }

        [Test]
        public void TestCSharp_Complete_Local_Types()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
interface IRoslynLanguageSource
{
}

";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "IRoslynLanguageSource");
            Assert.AreEqual(CompletionKind.Interface, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Local_Types_NotInMembers()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
interface IRoslynLanguageSource
{
}

int m;

m.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);
            Assert.False(completions.Select(c => c.Text).Contains("IRoslynLanguageSource"));
        }

        protected const string KEYWORD_SORT_PREFIX = "zzkw_";

        [Test]
        public void TestCSharp_Complete_Snippet_On()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

i";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "if");
            Assert.AreEqual("if", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.SortText == KEYWORD_SORT_PREFIX + "if2");
            Assert.AreEqual("if", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Snippet_Off()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

i";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = false };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            // NOTE:
            // monaco sorts completions and brings 'if' to the top.
            // we just find that completion to assert its kind as keyword
            CompletionInfo c = completions.First(c => c.Text == "if");
            Assert.AreEqual("if", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Snippet_On_For_ForEach()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

f";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "for");
            Assert.AreEqual("for", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.SortText == KEYWORD_SORT_PREFIX + "for2");
            Assert.AreEqual("for", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);

            c = completions.First(c => c.Text == "foreach");
            Assert.AreEqual("foreach", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.SortText == KEYWORD_SORT_PREFIX + "foreach2");
            Assert.AreEqual("foreach", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Snippet_On_While()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

w";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "while");
            Assert.AreEqual("while", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.SortText == KEYWORD_SORT_PREFIX + "while2");
            Assert.AreEqual("while", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Snippet_On_DoWhile()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

d";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "do");
            Assert.AreEqual("do", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.SortText == KEYWORD_SORT_PREFIX + "do2");
            Assert.AreEqual("do", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Snippet_On_Switch()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

s";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompleteOptions options = new() { Snippets = true };
            CompletionInfo[] completions = CompleteAtPosition(code, s.Length, options).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "switch");
            Assert.AreEqual("switch", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions.First(c => c.SortText == KEYWORD_SORT_PREFIX + "switch2");
            Assert.AreEqual("switch", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Signature_New()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

new Rhino.Geometry.Mesh(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @")");

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(signatures);

            SignatureInfo si;

            si = signatures.ElementAt(0);

            Assert.AreEqual("Mesh()", si.Text);
            Assert.AreEqual(0, si.Parameters.Length);
        }

        [Test]
        public void TestCSharp_Complete_Signature_NoNew()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

Rhino.Geometry.Mesh(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @")");

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(signatures);
        }

        [Test]
        public void TestCSharp_Complete_Signature_NewPlane()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino;

new Rhino.Geometry.Plane(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @")");

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(signatures.Length, 6);

            SignatureInfo si;

            si = signatures.ElementAt(0);
            Assert.AreEqual("Plane()", si.Text);
            Assert.AreEqual(0, si.Parameters.Length);

            si = signatures.ElementAt(1);
            Assert.AreEqual(1, si.Parameters.Length);

            si = signatures.ElementAt(2);
            Assert.AreEqual(2, si.Parameters.Length);
        }

        [Test]
        public void TestCSharp_Complete_Signature_Brep_ClosestPoint()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83208
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep b;

b.ClosestPoint(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @")");

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(signatures.Length, 2);

            SignatureInfo si;

            si = signatures.ElementAt(0);
            Assert.True(si.Text.StartsWith("Point3d ClosestPoint(Point3d testPoint)"));
            Assert.AreEqual(1, si.Parameters.Length);

            si = signatures.ElementAt(1);
            Assert.True(si.Text.StartsWith("bool ClosestPoint(Point3d testPoint, out Point3d closestPoint"));
            Assert.AreEqual(7, si.Parameters.Length);
        }

        [Test]
        public void TestCSharp_Complete_Signature_ScriptInstance_This_RhinoDocument()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86458
            string s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        this.RhinoDocument.ReadFileVersion(";
            var script = new Grasshopper1Script(s + @")
    }
}
");

            Code code = script.CreateCode();

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(signatures.Length, 1);

            SignatureInfo si;

            si = signatures.ElementAt(0);
            Assert.AreEqual("int ReadFileVersion()", si.Text);
            Assert.True(!string.IsNullOrWhiteSpace(si.Description));
            Assert.AreEqual(0, si.Parameters.Length);
        }

        [Test]
        public void TestCSharp_Complete_Signature_ScriptInstance_This_RhinoDocument_ObjectFindId()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86458
            string s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        this.RhinoDocument.Objects.Find(";
            var script = new Grasshopper1Script(s + @")
    }
}
");

            Code code = script.CreateCode();

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(signatures.Length, 2);

            SignatureInfo si;

            si = signatures.ElementAt(0);
            Assert.True(si.Text.Contains("Find(Guid objectId)"));
            Assert.True(!string.IsNullOrWhiteSpace(si.Description));
            Assert.AreEqual(1, si.Parameters.Length);

            si = signatures.ElementAt(1);
            Assert.True(si.Text.Contains("Find(uint runtimeSerialNumber)"));
            Assert.True(!string.IsNullOrWhiteSpace(si.Description));
            Assert.AreEqual(1, si.Parameters.Length);
        }

        [Test]
        public void TestCSharp_Complete_Signature_ScriptInstance_This_Component_AddedToDocument()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86458
            string s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        this.Component.AddedToDocument(";
            var script = new Grasshopper1Script(s + @")
    }
}
");
            Code code = script.CreateCode();

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(signatures.Length, 1);

            SignatureInfo si;

            si = signatures.ElementAt(0);
            Assert.True(si.Text.Contains("void AddedToDocument(GH_Document document)"));
            Assert.True(!string.IsNullOrWhiteSpace(si.Description));
            Assert.AreEqual(1, si.Parameters.Length);
        }

        static IEnumerable<TestCaseData> GetCompleteScriptInstanceOverrides()
        {
            string s;

            s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    override ";
            yield return new(s, s.Length) { TestName = nameof(TestCSharp_Complete_ScriptInstance_Overrides) + "_MethodDeclaration" };

            s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
    }

    override ";
            yield return new(s, s.Length) { TestName = nameof(TestCSharp_Complete_ScriptInstance_Overrides) + "_IncompleteDeclaration" };

            s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
    }

    override ";
            yield return new(s, s.Length) { TestName = nameof(TestCSharp_Complete_ScriptInstance_Overrides) + "_MethodDeclaration" };

            s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
    }

    override ";
            yield return new(s + @"

    public void Test()
    {
    }
}", s.Length) { TestName = nameof(TestCSharp_Complete_ScriptInstance_Overrides) + "_PropertyDeclaration" };
        }

        [Test, TestCaseSource(nameof(GetCompleteScriptInstanceOverrides))]
        public void TestCSharp_Complete_ScriptInstance_Overrides(string s, int position)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83291
            var script = new Grasshopper1Script(s);
            Code code = script.CreateCode();

            CompletionInfo[] completions = CompleteAtPosition(code, position).ToArray();

            Assert.GreaterOrEqual(completions.Length, 16);

            CompletionInfo c;

            const char TAB = '\t';

            c = completions.ElementAt(0);
            Assert.AreEqual("ClippingBox", c.Text);
            Assert.AreEqual($@"public override BoundingBox ClippingBox
{{
{TAB}get => base.ClippingBox;
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(1);
            Assert.AreEqual("AfterRunScript()", c.Text);
            Assert.AreEqual($@"public override void AfterRunScript()
{{
{TAB}base.AfterRunScript();
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(2);
            Assert.AreEqual("AppendAdditionalMenuItems(ToolStripDropDown menu)", c.Text);
            Assert.AreEqual($@"public override void AppendAdditionalMenuItems(ToolStripDropDown menu)
{{
{TAB}base.AppendAdditionalMenuItems(menu);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(3);
            Assert.AreEqual("BeforeRunScript()", c.Text);
            Assert.AreEqual($@"public override void BeforeRunScript()
{{
{TAB}base.BeforeRunScript();
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(4);
            Assert.AreEqual("DrawViewportMeshes(IGH_PreviewArgs args)", c.Text);
            Assert.AreEqual($@"public override void DrawViewportMeshes(IGH_PreviewArgs args)
{{
{TAB}base.DrawViewportMeshes(args);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(5);
            Assert.AreEqual("DrawViewportWires(IGH_PreviewArgs args)", c.Text);
            Assert.AreEqual($@"public override void DrawViewportWires(IGH_PreviewArgs args)
{{
{TAB}base.DrawViewportWires(args);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(6);
            Assert.AreEqual("Initialize()", c.Text);
            Assert.AreEqual($@"protected override void Initialize()
{{
{TAB}base.Initialize();
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(7);
            Assert.AreEqual("InvokeRunScript(RunContext context, Code code)", c.Text);
            Assert.AreEqual($@"public override void InvokeRunScript(RunContext context, Code code)
{{
{TAB}base.InvokeRunScript(context, code);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(8);
            Assert.AreEqual("Print(string text)", c.Text);
            Assert.AreEqual($@"public override void Print(string text)
{{
{TAB}base.Print(text);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(9);
            Assert.AreEqual("Print(string format, params object[] args)", c.Text);
            Assert.AreEqual($@"public override void Print(string format, params object[] args)
{{
{TAB}base.Print(format, args);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(10);
            Assert.AreEqual("Reflect(object obj)", c.Text);
            Assert.AreEqual($@"public override void Reflect(object obj)
{{
{TAB}base.Reflect(obj);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(11);
            Assert.AreEqual("Reflect(object obj, string method_name)", c.Text);
            Assert.AreEqual($@"public override void Reflect(object obj, string method_name)
{{
{TAB}base.Reflect(obj, method_name);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(12);
            Assert.AreEqual("Dispose()", c.Text);
            Assert.AreEqual($@"protected override void Dispose()
{{
{TAB}base.Dispose();
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(13);
            Assert.AreEqual("Equals(object obj)", c.Text);
            Assert.AreEqual($@"public override bool Equals(object obj)
{{
{TAB}return base.Equals(obj);
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(14);
            Assert.AreEqual("GetHashCode()", c.Text);
            Assert.AreEqual($@"public override int GetHashCode()
{{
{TAB}return base.GetHashCode();
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);

            c = completions.ElementAt(15);
            Assert.AreEqual("ToString()", c.Text);
            Assert.AreEqual($@"public override string ToString()
{{
{TAB}return base.ToString();
}}".ReplaceLineEndings(), c.CommitText);
            Assert.AreNotEqual(TextRange.Empty, c.Range);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Empty()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
void NoArguments() {}

var m = NoArguments(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Enum()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using Rhino.Geometry;
void Test(Continuity c) {}

var m = Test(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 14);

            string n;
            CompletionInfo c;

            n = nameof(Rhino.Geometry.Continuity);
            c = completions[0];
            Assert.AreEqual(n, c.Text);
            Assert.AreEqual(CompletionKind.Enum, c.Kind);
            Assert.AreEqual(n, c.CommitText);

            n = nameof(Rhino.Geometry.Continuity) + '.' + nameof(Rhino.Geometry.Continuity.C1_continuous);
            c = completions.First(c => c.Text == n);
            Assert.AreEqual(n, c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(n, c.CommitText);

            n = nameof(Rhino.Geometry.Continuity) + '.' + nameof(Rhino.Geometry.Continuity.C2_locus_continuous);
            c = completions.First(c => c.Text == n);
            Assert.AreEqual(n, c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(n, c.CommitText);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_BrepBrep_First()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino.Geometry;
using System.Collections.Generic;

Brep b;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("b", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);

            c = completions[1];
            Assert.AreEqual(nameof(Rhino.Geometry.Brep), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_BrepBrep_Second()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino.Geometry;
using System.Collections.Generic;

Brep b;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("b", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);

            c = completions[1];
            Assert.AreEqual(nameof(Rhino.Geometry.Brep), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_BrepBrep_Third()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino.Geometry;
using System.Collections.Generic;

Brep b;
double tolerance;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, b, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("tolerance", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);

            c = completions[1];
            Assert.AreEqual("double", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_BrepBrep_Fourth()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino.Geometry;
using System.Collections.Generic;

Brep b;
double tolerance;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, b, tolerance, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 1);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("out", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_BrepBrep_Fourth_NoOut()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino.Geometry;
using System.Collections.Generic;

Brep b;
double tolerance;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, b, tolerance, out ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            Assert.False(completions.Select(c => c.Text).Contains("out"));
        }

        [Test]
        public void TestCSharp_Complete_Arguments_BrepBrep_Fifth()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"// #! csharp
using System;
using Rhino.Geometry;
using System.Collections.Generic;

Brep b;
double tolerance;

var v = Rhino.Geometry.Intersect.Intersection.BrepBrep(b, b, tolerance, out Curve[] curves, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 1);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("out", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[1];
            Assert.AreEqual("out Point3d[] ", c.Text);
            Assert.AreEqual(CompletionKind.Snippet, c.Kind);

            c = completions[2];
            Assert.AreEqual("curves", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Caret_First()
        {
            // the caret is back in the first argument of a finished call:
            // its parameter counts, not the last one
            string s = @"// #! csharp
using Rhino.Geometry;

int count = 1;

void Test(int n, double d, CurveKnotStyle style) {}

Test(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + "count, 1.0, CurveKnotStyle.Chord);" + Environment.NewLine);

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(names);
            Assert.AreEqual("count", names[0]);
            Assert.IsFalse(names.Contains("CurveKnotStyle.Chord"));
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Caret_Middle()
        {
            // nothing typed yet in the second of three arguments: the values of its enum
            string s = @"// #! csharp
using Rhino.Geometry;

void Test(int n, CurveKnotStyle style, bool flag) {}

Test(1, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + ", true);" + Environment.NewLine);

            string[] names = CompleteAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.Contains("CurveKnotStyle.Chord", names);
            Assert.IsFalse(names.Contains("true"));
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Compiles()
        {
            // a call that already compiles gave nothing
            string s = @"// #! csharp
using System;

double x = 4;

Math.Sqrt(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + "x);" + Environment.NewLine);

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(names);
            Assert.AreEqual("x", names[0]);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Compiles_OtherOverload()
        {
            // Test() compiles, but its other overload takes a bool
            string s = @"// #! csharp
class Foo
{
    public static void Test() {}
    public static void Test(bool flag) {}

    void Run()
    {
        Test(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @");
    }
}");

            string[] names = CompleteAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.AreEqual(2, names.Length);
            Assert.Contains("true", names);
            Assert.Contains("false", names);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_AfterCall()
        {
            // the caret has left the call, so no arguments are offered
            string s = @"// #! csharp
void Test(bool flag) {}

Test(true)";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + ";" + Environment.NewLine);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        // a call over several lines completes as it does on one line (RH-99778):
        // with nothing typed, only the values of an enum or bool parameter
        [TestCase("Test(1,\n    CurveKnotStyle.Chord, ", ");", "true", 2)]
        [TestCase("Test(\n    1, ", ");", "CurveKnotStyle.Chord", 7)]
        [TestCase("Test(1,\n    ", ");", "CurveKnotStyle.Chord", 7)]
        [TestCase("Test(1,\n    ", ",\n    true);", "CurveKnotStyle.Chord", 7)]
        [TestCase("Test(\n    ", ");", null, 0)]
        [TestCase("if (flag\n    && ", ") {}", null, 0)]
        public void TestCSharp_Complete_NothingTyped_Multiline(string before, string after, string expected, int count)
        {
            string s = @"// #! csharp
using Rhino.Geometry;

bool flag = true;

void Test(int n, CurveKnotStyle style, bool on) {}

" + before;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + after + Environment.NewLine);

            string[] names = CompleteAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.AreEqual(count, names.Length);
            if (expected != null)
                Assert.Contains(expected, names);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Multiline()
        {
            // Ctrl+Space on a later line of a call puts what fits its parameter first
            string s = @"// #! csharp
using Rhino.Geometry;

int count = 1;

void Test(bool on, int n) {}

Test(true,
    ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + "count);" + Environment.NewLine);

            string[] names = CompleteExhaustiveAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.IsNotEmpty(names);
            Assert.AreEqual("count", names[0]);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_TrueFalse_On_Bool()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86659
            string s = @"// #! csharp
using System;
using Rhino;

RhinoApp.RunScript(0, "", "", ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            string[] names = completions.Select(c => c.Text).ToArray();

            Assert.Contains("true", names);
            Assert.Contains("false", names);
        }

        [Test]
        public void TestCSharp_Complete_Arguments_Empty_Last()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86659
            string s = @"// #! csharp
using System;
using Rhino;

RhinoApp.RunScript(0, """", """", false,";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        static IEnumerable<TestCaseData> TestCSharpCompleteArgumentsEmptyLastScriptInstanceCases()
        {
            string s;

            s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        this.RhinoDocument.Objects.Add(GeometryBase.FromJSON("""",";
            yield return new(s) { TestName = nameof(TestCSharp_Complete_Arguments_Empty_Last_ScriptInstance) + "_FromJSON" };

            s = @"// #! csharp
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, ref object a)
    {
        this.AddRuntimeMessage(GH_RuntimeMessageLevel.Blank, """",";
            yield return new(s) { TestName = nameof(TestCSharp_Complete_Arguments_Empty_Last_ScriptInstance) + "_FromJSON" };
        }

        [Test, TestCaseSource(nameof(TestCSharpCompleteArgumentsEmptyLastScriptInstanceCases))]
        public void TestCSharp_Complete_Arguments_Empty_Last_ScriptInstance(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86659
            var script = new Grasshopper1Script(s);
            Code code = script.CreateCode();

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_Members_Alias()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"
using System;
using I = System.IO;

I.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(System.IO.BinaryReader), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("System.IO", c.Documentation.Description);

            c = completions[1];
            Assert.AreEqual(nameof(System.IO.BinaryWriter), c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("System.IO", c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Members_Eto()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86465
            string s = @"using Eto.Forms;

class TexCell : TextBoxCell
{
    public TexCell()
    {
        var tc = new TexCell();
        tc.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"TextAlignment
    }
}
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 1);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("AutoSelectMode", c.Text);
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions[19];
            Assert.AreEqual("TextAlignment", c.Text);
            Assert.AreEqual(CompletionKind.Property, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Members_Namespaces_EtoDrawing_SystemDrawing()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86658
            string s = @"
using System.Drawing;
using Eto.Drawing;

Color c = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 4);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("Color", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("Eto.Drawing", c.Documentation.Description);

            c = completions[1];
            Assert.AreEqual("Color", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("System.Drawing", c.Documentation.Description);

            c = completions[2];
            Assert.AreEqual("new", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[3];
            Assert.AreEqual("default", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Members_ImplicitType_Foreach()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86658
            string s = @"
using System;
using System.Linq
using System.Collections.Generic;
using Rhino.Geometry;
IEnumerable<Brep> m = Enumerable.Empty<Brep>();
foreach(var n in m)
{
    n.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.Greater(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("AddEdgeCurve", c.Text);
            Assert.AreEqual(CompletionKind.Method, c.Kind);

            c = completions[1];
            Assert.AreEqual("AddSurface", c.Text);
            Assert.AreEqual(CompletionKind.Method, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Return_Void()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86709
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

class D : Rhino.Input.Custom.GetString
{
    protected void Empty()
    {
        return ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_Return_GetHashCode()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86709
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

class D : Rhino.Input.Custom.GetString
{
    public override int GetHashCode()
    {
        return ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 1);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("int", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("System", c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Return_Equals()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86709
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

class D : Rhino.Input.Custom.GetString
{
    public bool Equals(object obj)
    {
        bool result = false;
        return ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 4);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("false", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[1];
            Assert.AreEqual("true", c.Text);
            Assert.AreEqual(CompletionKind.Keyword, c.Kind);

            c = completions[2];
            Assert.AreEqual("result", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);
            Assert.AreEqual(string.Empty, c.Documentation.Description);

            c = completions[3];
            Assert.AreEqual("bool", c.Text);
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("System", c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Return_Function()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86709
            string s = @"// #! csharp
using System;
using Rhino.Geometry;

Brep model;

Brep LocalFunc()
{
    return ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 4);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("model", c.Text);
            Assert.AreEqual(CompletionKind.Variable, c.Kind);
            Assert.AreEqual(string.Empty, c.Documentation.Description);

            c = completions[1];
            Assert.AreEqual("Brep", c.Text);
            Assert.AreEqual(CompletionKind.Class, c.Kind);
            Assert.AreEqual("Rhino.Geometry", c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Complex_TypeArg()
        {
            string s = @"
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;

using Rhino.Runtime.Code.Text;
using Rhino.Runtime.Code.Diagnostics;
using Rhino.Runtime.Code.Environments;
using Rhino.Runtime.Code.Execution;

using Rhino.Runtime.Code.Languages.Roslyn.Core;

namespace Rhino.Runtime.Code.Languages.Roslyn.Core
{
    interface IRoslynLanguageSource
    {
        void BeginSupport();
        void EndSupport();
        IEnumerable<Diagnostic> GetDiagnostics();
        IEnumerable<HoverInfo> GetHovers(SupportRequest request, int position, HoverOptions options);
        IEnumerable<CompletionInfo> GetCompletions(SupportRequest request, int position, CompleteOptions options);
        IEnumerable<Signature";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"Info> GetSignatures(SupportRequest request, int position, CompleteSignatureOptions options);
    }
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 2);

            CompletionInfo c;

            c = completions.First(c => c.Text == "SignatureInfo");
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("Rhino.Runtime.Code.Languages", c.Documentation.Description);

            c = completions.First(c => c.Text == "SignatureParamInfo");
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("Rhino.Runtime.Code.Languages", c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Complex_NormalArg()
        {
            string s = @"
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;

using Rhino.Runtime.Code.Text;
using Rhino.Runtime.Code.Diagnostics;
using Rhino.Runtime.Code.Environments;
using Rhino.Runtime.Code.Execution;

using Rhino.Runtime.Code.Languages.Roslyn.Core;

namespace Rhino.Runtime.Code.Languages.Roslyn.Core
{
    interface IRoslynLanguageSource
    {
        void BeginSupport();
        void EndSupport();
        IEnumerable<Diagnostic> GetDiagnostics();
        IEnumerable<HoverInfo> GetHovers(SupportRequest request, int position, HoverOptions options);
        IEnumerable<CompletionInfo> GetCompletions(SupportRequest request, int position, CompleteOptions options);
        IEnumerable<SignatureInfo> GetSignatures(SupportRequest request, int position, ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @" options);
    }
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_Complex_NormalArg_Partial()
        {
            string s = @"
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;

using Rhino.Runtime.Code.Text;
using Rhino.Runtime.Code.Diagnostics;
using Rhino.Runtime.Code.Environments;
using Rhino.Runtime.Code.Execution;

using Rhino.Runtime.Code.Languages.Roslyn.Core;

namespace Rhino.Runtime.Code.Languages.Roslyn.Core
{
    interface IRoslynLanguageSource
    {
        void BeginSupport();
        void EndSupport();
        IEnumerable<Diagnostic> GetDiagnostics();
        IEnumerable<HoverInfo> GetHovers(SupportRequest request, int position, HoverOptions options);
        IEnumerable<CompletionInfo> GetCompletions(SupportRequest request, int position, CompleteOptions options);
        IEnumerable<SignatureInfo> GetSignatures(SupportRequest request, int position, Complete";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @" options);
    }
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 2);

            CompletionInfo c;

            c = completions.First(c => c.Text == "CompleteOptions");
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("Rhino.Runtime.Code.Languages", c.Documentation.Description);

            c = completions.First(c => c.Text == "CompleteSignatureOptions");
            Assert.AreEqual(CompletionKind.Struct, c.Kind);
            Assert.AreEqual("Rhino.Runtime.Code.Languages", c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Complex_SwitchCase_Enum()
        {
            string s = @"
using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Execution;

public abstract class RoslynCode<TLangVerison> : Code
{
    protected override void EndStreams(ResetStreamPolicy resetPolicy)
    {
        lock(s_iolock)
        {
            if (!s_hasStreams)
                return;

            TextWriter outstream;
            TextWriter errstream;

            switch(resetPolicy)
            {
                case ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.GreaterOrEqual(completions.Length, 2);

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual(nameof(ResetStreamPolicy), c.Text);
            Assert.AreEqual(CompletionKind.Enum, c.Kind);
            Assert.AreEqual("Rhino.Runtime.Code.Execution", c.Documentation.Description);

            c = completions[1];
            Assert.AreEqual(nameof(ResetStreamPolicy) + '.' + nameof(ResetStreamPolicy.ResetToPlatformStream), c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(string.Empty, c.Documentation.Description);

            c = completions[2];
            Assert.AreEqual(nameof(ResetStreamPolicy) + '.' + nameof(ResetStreamPolicy.ResetToStandardStream), c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(string.Empty, c.Documentation.Description);

            c = completions[3];
            Assert.AreEqual(nameof(ResetStreamPolicy) + '.' + nameof(ResetStreamPolicy.ResetToPreviousStream), c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
            Assert.AreEqual(string.Empty, c.Documentation.Description);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ReferenceEquals()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86740
            string s = @"
using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Execution;

public abstract class RoslynCode<TLangVerison> : Code
{
    public TLangVerison LanguageVersion { get; protected set; }

    protected RoslynCode(ILanguage lang, IEnviron env, string text, bool readOnly) : base(lang)
    {
        ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.Contains(nameof(ReferenceEquals), completions.Select(c => c.Text).ToArray());
        }

        [Test]
        public void TestCSharp_Complete_Complex_BaseMembers()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86740
            string s = @"
using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Execution;

public abstract class RoslynCode<TLangVerison> : Code
{
    public TLangVerison LanguageVersion { get; protected set; }

    protected RoslynCode(ILanguage lang, IEnviron env, string text, bool readOnly) : base(lang)
    {
        this.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions.First(c => c.Text == "BeginRunGroup");
            Assert.AreEqual(CompletionKind.Method, c.Kind);

            c = completions.First(c => c.Text == "CreateDiagnosticsSet");
            Assert.AreEqual(CompletionKind.Method, c.Kind);

            c = completions.First(c => c.Text == "MemberwiseClone");
            Assert.AreEqual(CompletionKind.Method, c.Kind);

            c = completions.First(c => c.Text == nameof(Code.CanBuild));
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions.First(c => c.Text == "DebugControls");
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions.First(c => c.Text == "DebugControlsSet");
            Assert.AreEqual(CompletionKind.Event, c.Kind);

            c = completions.First(c => c.Text == "EnvironSet");
            Assert.AreEqual(CompletionKind.Event, c.Kind);

            c = completions.First(c => c.Text == "m_debugControls");
            Assert.AreEqual(CompletionKind.Field, c.Kind);

            c = completions.First(c => c.Text == "m_contexts");
            Assert.AreEqual(CompletionKind.Field, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ExtensionMethods_Linq()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86744
            string s = @"
using System.Linq;
using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Execution;

public abstract class RoslynCode<TLangVerison> : Code
{
    public TLangVerison LanguageVersion { get; protected set; }

    protected RoslynCode(ILanguage lang, IEnviron env, string text, bool readOnly) : base(lang)
    {
        var m = Enumerable.Empty<int>();
        m.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions.First(c => c.Text == "ElementAt");
            Assert.AreEqual(CompletionKind.Method, c.Kind);

            c = completions.First(c => c.Text == "OrderBy");
            Assert.AreEqual(CompletionKind.Method, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression()
        {
            string s = @"
using System;
using System.IO;
Console.SetOut(new StreamWriter() { ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.AreEqual(2, completions.Length);

            CompletionInfo c;

            c = completions.First(c => c.Text == "AutoFlush =");
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions.First(c => c.Text == "NewLine =");
            Assert.AreEqual(CompletionKind.Property, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_NewLine()
        {
            string s = @"
using System;
using System.IO;
Console.SetOut(new StreamWriter() {
    ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
}");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.AreEqual(2, completions.Length);

            CompletionInfo c;

            c = completions.First(c => c.Text == "AutoFlush =");
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions.First(c => c.Text == "NewLine =");
            Assert.AreEqual(CompletionKind.Property, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_Imported()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86740
            string s = @"
# r ""Rhino.Runtime.Code.Languages.Roslyn.dll""
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;

using Rhino.Runtime.Code.Text;
using Rhino.Runtime.Code.Diagnostics;
using Rhino.Runtime.Code.Environments;
using Rhino.Runtime.Code.Execution;

using Rhino.Runtime.Code.Languages.Roslyn.Core;

using Rhino.Geometry;

namespace Rhino.Runtime.Code.Languages.Roslyn.Core
{
    public abstract class RoslynCode<TLangVerison> : Code
    {
        public TLangVerison LanguageVersion { get; protected set; }

        protected RoslynCode(ILanguage lang, IEnviron env, string text, bool readOnly) : base(lang)
        {
            
";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions.First(c => c.Text == "RoslynLanguageRuntime");
            Assert.AreEqual(CompletionKind.Class, c.Kind);

            c = completions.First(c => c.Text == "RoslynTracer");
            Assert.AreEqual(CompletionKind.Class, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_InString_Interpolated()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string msg = $""Processing took {t";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            // NOTE:
            // monaco sorts 't' at the top since 't' is already typed
            CompletionInfo c = completions.Where(c => c.Text.StartsWith("t")).First();
            Assert.AreEqual("t", c.Text);
        }

        [Test]
        public void TestCSharp_Complete_InString_Interpolated_Member()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string msg = $""Processing took {t.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c = completions[0];

            Assert.AreEqual("Add", c.Text);
            Assert.AreEqual(CompletionKind.Method, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_InString_Interpolated_Member_Completed()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string msg = $""Processing took {t.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"} some other text"";
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c = completions[0];

            Assert.AreEqual("Add", c.Text);
            Assert.AreEqual(CompletionKind.Method, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_InString_Interpolated_TextPart()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string msg = $""Processing ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"took {t.");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_InString_Multiline_Interpolated()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string f = $@""
using {t";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            // NOTE:
            // monaco sorts 't' at the top since 't' is already typed
            CompletionInfo c = completions.Where(c => c.Text.StartsWith("t")).First();
            Assert.AreEqual("t", c.Text);
        }

        [Test]
        public void TestCSharp_Complete_InString_Multiline_Interpolated_Member()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string f = $@""
using {t.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c = completions[0];

            Assert.AreEqual("Add", c.Text);
            Assert.AreEqual(CompletionKind.Method, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_InString_Multiline_Interpolated_Member_Completed()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string f = $@""
using {t.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"} some other text"";
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c = completions[0];

            Assert.AreEqual("Add", c.Text);
            Assert.AreEqual(CompletionKind.Method, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_InString_Multiline_Interpolated_TextPart()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87258
            string s = @"// #! csharp
using System;
TimeSpan t = TimeSpan.FromSeconds(5);
string f = $@""
using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"{t.");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsEmpty(completions);
        }

        [Test]
        public void TestCSharp_Complete_NoDuplicateLocals()
        {
            string s = @"// #! csharp
using System;
void Foo(int input)
{
}

";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            Assert.IsNotEmpty(completions);
            Assert.AreEqual(1, completions.Where(c => c.Text == "Foo").Count());
        }

        static IEnumerable<TestCaseData> TestCSharpCompleteBuiltinParams()
        {
            string s;

            s = @"// #! csharp
using System;

";
            yield return new(s) { TestName = nameof(TestCSharp_Complete_Builtin_Params) + "_Empty" };

            s = @"// #! csharp
using System;
__is_interactive__;
__rhino_command__;

";

            yield return new(s) { TestName = nameof(TestCSharp_Complete_Builtin_Params) + "_WithMany" };
        }

        [Test, TestCaseSource(nameof(TestCSharpCompleteBuiltinParams))]
        public void TestCSharp_Complete_Builtin_Params(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85076
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            var context = new RunContext();
            RhinoCode.ProjectServers.TryPrepareContext(LanguageSpec.CSharp, context);
            code.Inputs.Set(context.Inputs.Parameters);
            code.Outputs.Set(context.Outputs.Parameters);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            Assert.IsNotEmpty(completions);

            foreach (var input in context.Inputs.Parameters)
            {
                CompletionInfo c = completions.First(c => c.Text == input);
                Assert.AreEqual(CompletionKind.Variable, c.Kind);
            }

            foreach (var output in context.Outputs.Parameters)
            {
                CompletionInfo c = completions.First(c => c.Text == output);
                Assert.AreEqual(CompletionKind.Variable, c.Kind);
            }
        }

        [Test]
        public void TestCSharp_Load_Without_Space()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87073
            string fpath = string.Empty;
            Assert.True(TryGetTestFile(@"cs\load\space.cs", out fpath));

            string s = @"
// csharp
#load """ + fpath + @"""

using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "Tools");
            Assert.AreEqual(CompletionKind.Module, c.Kind);
        }

        [Test]
        public void TestCSharp_Load_With_Space()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87073
            string fpath = string.Empty;
            Assert.True(TryGetTestFile(@"cs\load\space.cs", out fpath));

            string s = @"
// csharp
# load """ + fpath + @"""

using ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(completions);

            CompletionInfo c;

            c = completions.First(c => c.Text == "Tools");
            Assert.AreEqual(CompletionKind.Module, c.Kind);
        }

        [Test]
        public void TestCSharp_Load_Completion()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-87073
            string fpath = string.Empty;
            Assert.True(TryGetTestFile(@"cs\load\space.cs", out fpath));

            string s = @"
// csharp
#load """ + fpath + @"""

using Tools;

var m = new Test(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).Where(cs => cs.Text.StartsWith("Test(")).ToArray();

            Assert.AreEqual(3, signatures.Length);

            SignatureInfo cs = signatures[2];
            Assert.True(cs.Description.Contains("Test description"));
        }

        [Test]
        public void TestCSharp_Load_Completion_AtEnd()
        {
            // the script's own text must not follow the caret a second time
            Assert.True(TryGetTestFile(@"cs\load\space.cs", out string fpath));

            string s = @"
// csharp
#load """ + fpath + @"""

using Rhino.Geometry;

Curve first = null;
Curve c = fir";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.AreEqual(1, completions.Count(c => c.Text == "first"));
        }

        // '#' is a directive only as the first thing on its line
        [TestCase("var hex = \"#", "\";")]
        [TestCase("// item #", "")]
        public void TestCSharp_Complete_Directive_NotFirst(string before, string after)
        {
            string s = "// #! csharp\n" + before;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + after + Environment.NewLine);

            Assert.IsEmpty(CompleteAtPosition(code, s.Length));
        }

        // nothing is offered while a new name is typed
        [TestCase("class Are", " {}")]
        [TestCase("enum Are", " {}")]
        [TestCase("void Are", "() {}")]
        [TestCase("class A { double Are", " { get; set; } }")]
        [TestCase("class A { void Are", "() {} }")]
        public void TestCSharp_Complete_DeclaringName(string before, string after)
        {
            string s = "// #! csharp\n" + before;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + after + Environment.NewLine);

            Assert.IsEmpty(CompleteAtPosition(code, s.Length));
        }

        [TestCase("System.Drawing")]
        [TestCase("Eto.Drawing")]
        public void TestCSharp_CompleteDocs_SameName(string ns)
        {
            // each of two types with the same name gets its own docs
            string s = @"// #! csharp
using System.Drawing;
using Eto.Drawing;

";
            CompletionDocs docs = CompleteDocs(s, new CompletionInfo("Color", new CompletionDocs(string.Empty, ns), "Color", "Color", CompletionKind.Struct));

            Assert.That(docs.Detail, Does.Contain(ns + ".Color"));
        }

        [Test]
        public void TestCSharp_CompleteDocs_EnumValue()
        {
            string s = @"// #! csharp
using Rhino.Geometry;

CurveKnotStyle k = ";
            const string VALUE = "CurveKnotStyle.Chord";
            CompletionDocs docs = CompleteDocs(s, new CompletionInfo(VALUE, CompletionDocs.Empty, VALUE, VALUE, CompletionKind.EnumMember));

            Assert.That(docs.Detail, Does.Contain("Chord"));
        }

        [TestCase("var b = new System.Text.StringBuilder() { ", "Capacity =", CompletionKind.Property, "Capacity")]
        [TestCase("class A { public override ", "ToString()", CompletionKind.Method, "ToString()")]
        public void TestCSharp_CompleteDocs_Member(string s, string text, CompletionKind kind, string expected)
        {
            CompletionDocs docs = CompleteDocs("// #! csharp\n" + s, new CompletionInfo(text, CompletionDocs.Empty, text, text, kind));

            Assert.That(docs.Detail, Does.Contain(expected));
        }

        [Test]
        public void TestCSharp_Hover_Summary()
        {
            string s = @"// #! csharp
Tool.Ma";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"ke();

class Tool
{
    /// <summary>Makes a box.</summary>
    public static void Make() {}
}
");

            string[] hovers = HoverAtPosition(code, s.Length);

            Assert.AreEqual(2, hovers.Length);
            Assert.That(hovers[0], Does.Contain("Make()"));
            Assert.AreEqual("Makes a box.", hovers[1]);
        }

        [Test]
        public void TestCSharp_Hover_Summary_DotNet()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99781
            string s = @"// #! csharp
System.Math.Sq";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + "rt(4);" + Environment.NewLine);

            string[] hovers = HoverAtPosition(code, s.Length);

            Assert.That(hovers.Last(), Does.Contain("square root"));
        }

        [Test]
        public void TestCSharp_Complete_Members_NoDuplicates()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99779
            // the method and the extension with the same name are one item
            string s = @"// #! csharp
using System.Collections.Generic;

List<int> list = new List<int>();
list.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            string[] names = CompleteAtPosition(code, s.Length).Select(c => c.Text).ToArray();

            Assert.AreEqual(1, names.Count(n => n == "AsReadOnly"));
        }

        [Test]
        public void TestCSharp_Complete_Signature_Closes()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-99780
            string s = @"// #! csharp
System.Math.Abs(1";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + ");" + Environment.NewLine);

            Assert.IsNotEmpty(CompleteSignatureAtPosition(code, s.Length));
            // right after ')'
            Assert.IsEmpty(CompleteSignatureAtPosition(code, s.Length + 1));
        }

        static string[] HoverAtPosition(Code code, int position)
        {
            code.Language.Support.BeginSupport(code);
            string[] hovers = code.Language.Support.Hover(SupportRequest.Empty(), code, position, HoverOptions.Empty)
                                                   .Select(h => h.Text)
                                                   .ToArray();
            code.Language.Support.EndSupport(code);
            return hovers;
        }

        [Test]
        public void TestCSharp_Complete_Generic_Close()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96978
            // typing '>' does not open a list
            string s = "// #! csharp\nusing System.Collections.Generic;\nList<int>";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            Assert.IsEmpty(CompleteAtPosition(code, s.Length));
        }

        // Ctrl+Space also works in an empty script and right after '>'
        [TestCase("")]
        [TestCase("int a = 1;\nbool b = a >")]
        public void TestCSharp_Complete_Exhaustive_NotEmpty(string s)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            Assert.IsNotEmpty(CompleteExhaustiveAtPosition(code, s.Length));
        }

        static CompletionDocs CompleteDocs(string s, CompletionInfo completion)
        {
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + Environment.NewLine);

            code.Language.Support.BeginSupport(code);
            CompletionDocs docs = code.Language.Support.CompleteDocs(SupportRequest.Empty(), code, s.Length, completion, CompleteOptions.Empty);
            code.Language.Support.EndSupport(code);
            return docs;
        }

        [Test]
        public void TestCSharp_Complete_Before_Refernce()
        {
            string s = @"
using System;
using Rhino.Runtime.Code;

RhinoCode.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
# r ""Rhino.Runtime.Code.Languages.Roslyn.dll""
string s = @""
# r ""Rhino.Runtime.Code.Languages.Roslyn.dll""
"";
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            Assert.That(completions.Any(c => c.Text == "Languages"));
        }

        [Test]
        public void TestCSharp_Complete_Before_Load()
        {
            string s = @"
using System;
using Rhino.Runtime.Code;

RhinoCode.";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
# load test.cs
string s = @""
# load test.cs
"";
");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();
            Assert.That(completions.Any(c => c.Text == "Languages"));
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_BaseProperties()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;
PixelLayout p = new () { ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.That(completions.Length, Is.GreaterThan(2));

            CompletionInfo c;

            c = completions.First(c => c.Text == "AllowDrop =");
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions.First(c => c.Text == "Contents = {");
            Assert.AreEqual(CompletionKind.Property, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_Adder()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;
GridView gv = new () { ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.That(completions.Length, Is.GreaterThan(2));

            CompletionInfo c;

            c = completions.First(c => c.Text == "Bindings = {");
            Assert.AreEqual(CompletionKind.Property, c.Kind);

            c = completions.First(c => c.Text == "Columns = {");
            Assert.AreEqual(CompletionKind.Property, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_NewLine_Empty()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;
GridView gv = new() {
    ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length)
                                          .Where(c => c.Text.Contains(" ="))
                                          .ToArray();

            Assert.That(completions.Length, Is.Zero);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_NoDuplicates()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;
GridView gv = new() {
    AllowColumnReordering = false,
    ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
};");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            Assert.That(completions.Length, Is.GreaterThan(2));
            Assert.That(completions.Any(c => c.Text == "AllowColumnReordering ="), Is.False);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_Assign()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;
Label d = new() {
    TextAlignment = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
};");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length).ToArray();

            CompletionInfo c;

            c = completions[0];
            Assert.AreEqual("TextAlignment", c.Text);
            Assert.AreEqual(CompletionKind.Enum, c.Kind);

            c = completions[1];
            Assert.AreEqual("TextAlignment.Left", c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);

            c = completions[2];
            Assert.AreEqual("TextAlignment.Center", c.Text);
            Assert.AreEqual(CompletionKind.EnumMember, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_Assign_Collection()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;

StackLayout s = new StackLayout()
{
    AllowDrop = false,
    Items = {
        ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
    },
};");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length)
                                          .Where(c => c.Text.Contains(" ="))
                                          .ToArray();

            Assert.That(completions.Length, Is.Zero);
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_SuggestAssigns()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;

StackLayout s = new StackLayout()
{";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
    AllowDrop = false,
    Items = {
        
    },
};");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length)
                                          .Where(c => c.Text.Contains(" ="))
                                          .ToArray();

            Assert.That(completions.Length, Is.GreaterThan(0));
        }

        [Test]
        public void TestCSharp_Complete_Complex_ObjectInitExpression_DoesNotSuggestAssigns()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89648
            string s = @"
using Eto.Forms;

StackLayout s = new StackLayout()
{
    ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + @"
    AllowDrop = false,
    Items = {
        
    },
};");

            CompletionInfo[] completions = CompleteAtPosition(code, s.Length)
                                          .Where(c => c.Text.Contains(" ="))
                                          .ToArray();

            Assert.That(completions.Length, Is.Zero);
        }

        [Test]
        public void TestCSharp_Complete_Locals_In_Assign()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-89992
            string s = @"
using System;
using Rhino.Input;
using Rhino.Input.Custom;

var gp = new GetPoint();
GetResult r = ";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            CompletionInfo[] completions = CompleteExhaustiveAtPosition(code, s.Length)
                                          .ToArray();

            Assert.That(completions.Length, Is.Not.Zero);

            CompletionInfo c = completions.First(c => c.Text == "gp");
            Assert.AreEqual(CompletionKind.Variable, c.Kind);
        }

        [Test]
        public void TestCSharp_Complete_Signature_Nested()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-81743
            string s = @"
using System;
using Rhino;
using Rhino.Geometry;
Rhino.Geometry.Intersect.Intersection.BrepBrep(new Cylinder(), new Circle(";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + "\n");

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.That(signatures.Length, Is.EqualTo(8));

            SignatureInfo c = signatures.FirstOrDefault(c => c.Text == "Circle()");
            Assert.NotNull(c);
        }

        [Test]
        public void TestCSharp_Complete_Signature_Nested_Parent()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-81743
            string s = @"
using System;
using Rhino;
using Rhino.Geometry;
Rhino.Geometry.Intersect.Intersection.BrepBrep(new Cylinder(), new Circle()";
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + "\n");

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();
            Assert.That(signatures.Length, Is.EqualTo(2));

            SignatureInfo c = signatures.FirstOrDefault(c => c.Text.StartsWith("bool BrepBrep("));
            Assert.NotNull(c);
        }

        // the marked parameter is the one at the caret, also in a finished call
        [TestCase("Test(", "1, 2.0, true);", 0)]
        [TestCase("Test(1", ", 2.0, true);", 0)]
        [TestCase("Test(1, ", "2.0, true);", 1)]
        [TestCase("Test(1, 2.0, ", "true);", 2)]
        [TestCase("new System.Text.StringBuilder(", "\"a\", 16);", 0)]
        [TestCase("new System.Text.StringBuilder(\"a\", ", "16);", 1)]
        public void TestCSharp_Complete_Signature_Caret(string before, string after, int expected)
        {
            string s = @"// #! csharp
void Test(int n, double d, bool flag) {}

" + before;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + after + Environment.NewLine);

            SignatureInfo[] signatures = CompleteSignatureAtPosition(code, s.Length).ToArray();

            Assert.IsNotEmpty(signatures);
            Assert.AreEqual(expected, signatures[0].ParameterIndex);
        }

        // every argument past the last parameter stays on a params parameter
        [TestCase("Join(", "void Join(", 0)]
        [TestCase("Join(\",\", ", "void Join(", 1)]
        [TestCase("Join(\",\", 1, ", "void Join(", 1)]
        [TestCase("Join(\",\", 1, 2, 3, ", "void Join(", 1)]
        [TestCase("Pair(1, 2, ", "void Pair(", 2)]
        public void TestCSharp_Complete_Signature_Params(string before, string signature, int expected)
        {
            string s = @"// #! csharp
void Join(string separator, params int[] values) {}
void Pair(int a, int b) {}

" + before;
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s + ");" + Environment.NewLine);

            SignatureInfo si = CompleteSignatureAtPosition(code, s.Length).FirstOrDefault(c => c.Text.StartsWith(signature));

            Assert.NotNull(si);
            Assert.AreEqual(expected, si.ParameterIndex);
        }

        static IEnumerable<TestCaseData> TestCSharpEnvironmentExit()
        {
            string s;

            s = @"
using System;
void Test() => Environment.Exit(-1);
Test();
";
            yield return new(s) { TestName = nameof(TestCSharp_Environment_Exit) + "_Arrow" };

            s = @"
using System;
void Test()
{
    Environment.Exit(-1);
}
Test();
";
            yield return new(s) { TestName = nameof(TestCSharp_Environment_Exit) + "_Body" };

            s = @"
using System;
static void Test() => Environment.Exit(-1);
Test();
";
            yield return new(s) { TestName = nameof(TestCSharp_Environment_Exit) + "_Static_Arrow" };

            s = @"
using System;
static void Test()
{
    Environment.Exit(-1);
}
Test();
";
            yield return new(s) { TestName = nameof(TestCSharp_Environment_Exit) + "_Static_Body" };
        }

        [Test, TestCaseSource(nameof(TestCSharpEnvironmentExit))]
        public void TestCSharp_Environment_Exit(string s)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86127
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);

            ExitException ee = Assert.Throws<ExitException>(() => code.Run());
            Assert.AreNotEqual(ee.Position, TextPosition.None);
        }

        static IEnumerable<TestCaseData> TestCSharpContextWriteLine()
        {
            string s;

            s = @"
using System;
void Test() => Console.WriteLine();
";
            yield return new(s, true) { TestName = nameof(TestCSharp_Environment_Exit) + "_Arrow" };

            s = @"
using System;
void Test()
{
    Console.WriteLine();
}
";
            yield return new(s, true) { TestName = nameof(TestCSharp_Environment_Exit) + "_Body" };

            s = @"
using System;
static void Test() => Console.WriteLine();
";
            yield return new(s, false) { TestName = nameof(TestCSharp_Environment_Exit) + "_Static_Arrow" };

            s = @"
using System;
static void Test()
{
    Console.WriteLine();
}
";
            yield return new(s, false) { TestName = nameof(TestCSharp_Environment_Exit) + "_Static_Body" };
        }

        [Test, TestCaseSource(nameof(TestCSharpContextWriteLine))]
        public void TestCSharp_Context_WriteLine(string s, bool contextWrite)
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86127
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(s);
            Assert.IsTrue(code.Text.TryGetTransformed(new RunContext(), out string xformed));

            if (contextWrite)
                Assert.IsTrue(xformed.Contains("__context__.WriteLine"));
            else
                Assert.IsFalse(xformed.Contains("__context__.WriteLine"));
        }

        [Test]
        public async Task TestCSharp_Compile_AsyncForEach()
        {
            // ensure code with async enumerator does not throw compile errors
            var script = @"// #! csharp
// async: true
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

async IAsyncEnumerable<int> CountAsync(int start, int count, [EnumeratorCancellation] CancellationToken ct = default)
{
    for (int i = 0; i < count; i++)
    {
        ct.ThrowIfCancellationRequested();
        await Task.Delay(500, ct);     // async work between items
        yield return start + i;        // emit one item at a time
    }
}

await foreach (var n in CountAsync(10, 5, default))
{
    Console.WriteLine(n);
}
";

            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(script);
            // async code must end on the thread it started on, and awaits continue on the UI thread
            Task run = Task.CompletedTask;
            SetupFixture.InvokeOnUI(() => run = code.RunAsync(new RunContext()));
            Assert.DoesNotThrowAsync(() => run);
        }

        [Test]
        public void TestCSharp_DebugTracing_StaticFunction_BeforeLastLine()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94580
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;

Foo(Rhino.RhinoDoc.ActiveDoc);          // LINE 5
Console.WriteLine();                    // LINE 6

static void Foo(RhinoDoc doc)
{
  return;                               // LINE 10
}

static void Test(RhinoDoc doc)
{
  return;
}
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (5, ExecEvent.Line, DebugAction.StepIn),
                new (10, ExecEvent.Line, DebugAction.StepOver),
                new (5, ExecEvent.Return, DebugAction.StepOver),
                new (6, ExecEvent.Line, DebugAction.StepIn),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 5));
            controls.PauseOnStep += (step, frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StaticFunction_LastLine()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94580
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;

Console.WriteLine();                    // LINE 5
Foo(Rhino.RhinoDoc.ActiveDoc);          // LINE 6

static void Foo(RhinoDoc doc)
{
  return;                               // LINE 10
}

static void Test(RhinoDoc doc)
{
  return;
}
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (5, ExecEvent.Line, DebugAction.StepOver),
                new (6, ExecEvent.Line, DebugAction.StepIn),
                new (10, ExecEvent.Line, DebugAction.StepOver),
                new (6, ExecEvent.Return, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 5));
            controls.PauseOnStep += (step, frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_StaticFunction_FinalLine()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94580
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
using Rhino;

static void Foo(RhinoDoc doc)
{
  return;                               // LINE 7
}

static void Test(RhinoDoc doc)
{
  return;
}

Console.WriteLine();                    // LINE 15
Foo(Rhino.RhinoDoc.ActiveDoc);          // LINE 16
");

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventStep>
            {
                new (15, ExecEvent.Line, DebugAction.StepOver),
                new (16, ExecEvent.Line, DebugAction.StepIn),
                new (7, ExecEvent.Line, DebugAction.StepOver),
                new (16, ExecEvent.Return, DebugAction.StepOver),
            };
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 15));
            controls.PauseOnStep += (step, frame) =>
            {
                bool pass = frame.Event == step.Event && frame.Reference.Position.LineNumber == step.Line;
                if (!pass)
                    TestContext.Progress.WriteLine($"{step.Line} !! {frame.Event} {frame.Reference.Position}");
                Assert.IsTrue(pass);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_Compile_LocalFunctionWithAccessModifier()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94870
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
int m = 42;
public double TestLocalFunctionWithAccessModifier()
{
    return 1.0d;
}
");

            Assert.DoesNotThrow(() => code.Build(new BuildContext()));
            Assert.DoesNotThrow(() => code.Build(new DebugContext()));
        }

        [Test]
        public void TestCSharp_ExecuteTrace()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85987
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;

void Test1()
{
  throw new Exception(""Expected Exception"");
}

void Test2()
{
  Test1();
}

Test2();
");

            ExecuteException ee = Assert.Throws<ExecuteException>(() => code.Run(new RunContext()));
            Assert.That(ee.Trace.Count, Is.EqualTo(4));

            ExecuteTraceLine t;
            ExecuteTraceLine[] traces = ee.Trace.ToArray();

            t = traces[0];
            Assert.True(t.Kind == ExecuteTraceLineKind.Exception);

            t = traces[1];
            Assert.True(t.Kind == ExecuteTraceLineKind.SourceLink);
            Assert.True(t.TryGetFrame(out string frame));
            Assert.That(frame, Is.EqualTo("Test1()"));

            t = traces[2];
            Assert.True(t.Kind == ExecuteTraceLineKind.SourceLink);
            Assert.True(t.TryGetFrame(out frame));
            Assert.That(frame, Is.EqualTo("Test2()"));

            t = traces[3];
            Assert.True(t.Kind == ExecuteTraceLineKind.SourceLink);
            Assert.True(t.TryGetFrame(out frame));
            Assert.That(frame, Is.EqualTo("Main()"));
        }

        [Test]
        public void TestCSharp_Compile_NET8_0()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"
using System;
Console.WriteLine(""Test"");
");

            SourceBinary b = code.BuildBinary(new BuildContext());
            EnsureTargetFramework(b, TargetFramework.NETCore(8, 0));
        }

        [Test]
        public void TestCSharp_Compile_NET9_0()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// net9.0
using System;
Console.WriteLine(""Test"");
");

            SourceBinary b = code.BuildBinary(new BuildContext());
            EnsureTargetFramework(b, TargetFramework.NETCore(9, 0));
        }

        [Test]
        public void TestCSharp_Compile_NET10_0()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// net10.0
using System;
Console.WriteLine(""Test"");
");

            SourceBinary b = code.BuildBinary(new BuildContext());
            EnsureTargetFramework(b, TargetFramework.NETCore(10, 0));
        }

        [Test]
        public void TestCSharp_Compile_NETFramework_Long()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// netframework
using System;
Console.WriteLine(""Test"");
");

            SourceBinary b = code.BuildBinary(new BuildContext());
            EnsureTargetFramework(b, TargetFramework.LatestNETFramework);
        }

        [Test]
        public void TestCSharp_Compile_NETFramework()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// netfx
using System;
Console.WriteLine(""Test"");
");

            SourceBinary b = code.BuildBinary(new BuildContext());
            EnsureTargetFramework(b, TargetFramework.LatestNETFramework);
        }

        [Test]
        public void TestCSharp_Compile_NETStandard()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// netstandard
using System;
Console.WriteLine(""Test"");
");

            SourceBinary b = code.BuildBinary(new BuildContext());
            EnsureTargetFramework(b, TargetFramework.LatestNETStandard);
        }

        [Test]
        public void TestCSharp_Compile_NET8_0_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"

int Test() {
#if NET8_0
    return 42;
#else
    return 0;
#endif
}

x = Test();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TestCSharp_Compile_NET9_0_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// net9.0

int Test() {
#if NET9_0
    return 42;
#else
    return 0;
#endif
}

x = Test();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TestCSharp_Compile_NET10_0_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// net10.0

int Test() {
#if NET10_0
    return 42;
#else
    return 0;
#endif
}

x = Test();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TestCSharp_Compile_NETX_OR_GREATER_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// net10.0

int Test8() {
#if NET8_0_OR_GREATER
    return 42;
#else
    return 0;
#endif
}

int Test9() {
#if NET9_0_OR_GREATER
    return 42;
#else
    return 0;
#endif
}

int Test10() {
#if NET10_0_OR_GREATER
    return 42;
#else
    return 0;
#endif
}

x = Test10() + Test9() + Test8();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42 * 3, result);
        }

        [Test]
        public void TestCSharp_Compile_NETFramework_Long_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// netframework

int Test() {
#if NETFRAMEWORK
    return 42;
#else
    return 0;
#endif
}

x = Test();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TestCSharp_Compile_NETFramework_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// netfx

int Test() {
#if NETFRAMEWORK
    return 42;
#else
    return 0;
#endif
}

x = Test();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TestCSharp_Compile_NETStandard_Guards()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-96184
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"// netstandard

int Test() {
#if NETSTANDARD
    return 42;
#else
    return 0;
#endif
}

x = Test();
");

            RunContext c = GetRunContext();
            c.Outputs.Set("x", 0);
            code.Run(c);

            int result = c.Outputs.Get<int>("x");
            Assert.AreEqual(42, result);
        }

        [Test]
        public void TestCSharp_Unassigned_Global_Compile()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-95196
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"using System;
void Test() {
  int m = M();
  SomeCall(out int[] numbers);
  int M()
  {
    return numbers[0];
  }
}

void SomeCall(out int[] numbers)
{
  numbers = Array.Empty<int>();
}

Test();
");

            CompileException ex = Assert.Throws<CompileException>(() => code.Build(new BuildContext()));
            Assert.AreEqual(3, ex.Diagnosis.First().Reference.Position.LineNumber);
        }

        [Test]
        public void TestCSharp_Unassigned_Global_DebugCompile()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-95196
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"using System;
int m = M();
SomeCall(out int[] numbers);
int M()
{
    // ensure breakpoint here does not try to capture global 'm' or 'numbers'
    return 42;
}

void SomeCall(out int[] numbers)
{
  numbers = Array.Empty<int>();
}
");

            code.DebugControls = new DebugContinueAllControls();
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_DebugTracing_CallStack_CrossFile_Returns()
        {
            // NOTE:
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-97648
            ILanguage csharp = GetLanguage(LanguageSpec.CSharp);

            TryGetTestFilesPath(out string fileDir);
            ILanguageLibrary library = csharp.CreateLibrary(new Uri(Path.Combine(fileDir, "cs", "debug_stack")));

            Code code = csharp.CreateCode(
@"
using StackDebug;
int Test() {
    return StackLib.GetValue();
}
Test();
Test();
Test();
");
            code.Libraries.Add(library);

            var controls = new DebugPauseDetectorControls<ExpectedPauseEventDepthStep>
            {
                // pause on first Test() call. callstack: script
                new (6, ExecEvent.Line, 1, true, DebugAction.StepIn),
                // pause inside Test(). callstack: Test > script
                new (4, ExecEvent.Line, 2, true, DebugAction.StepIn),
                // pause inside StackLib.GetValue() in the library file.
                // callstack: GetValue > Test > script
                new (-1, ExecEvent.Line, 3, false, DebugAction.Continue),
                // pause on second Test() call. 'return' frames of the completed
                // call (GetValue and Test) must be unrolled. callstack: script
                new (7, ExecEvent.Line, 1, true, DebugAction.Continue),
                // pause on third Test() call. callstack: script
                new (8, ExecEvent.Line, 1, true, DebugAction.Continue),
            };

            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 6));
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 7));
            controls.Breakpoints.Add(new CodeReferenceBreakpoint(code, 8));

            controls.PauseOnStep += (ExpectedPauseEventDepthStep step, ExecFrame frame) =>
            {
                Assert.AreEqual(step.Event, frame.Event);
                if (step.Line > 0)
                    Assert.AreEqual(step.Line, frame.Reference.Position.LineNumber);
                if (step.InCodeFile)
                    Assert.AreEqual(code.Uri, frame.Reference.Uri);
                else
                    Assert.AreNotEqual(code.Uri, frame.Reference.Uri);
                Assert.AreEqual(step.Depth, controls.Results.CurrentThread.Frames.Length);
            };

            code.DebugControls = controls;
            Assert.DoesNotThrow(() => code.Debug(new DebugContext()));
        }

        [Test]
        public void TestCSharp_Format_DefaultIndentsWithSpaces()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-98171
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"public class Test
{
public void Run()
{
int x = 42;
}
}
");

            code.Language.Support.BeginSupport(code);
            string result = code.Language.Support.Format(SupportRequest.Empty(), code, FormatOptions.Empty);
            code.Language.Support.EndSupport(code);

            // unset IndentWithSpaces must fall back to spaces like every other
            // language path does. this used to default to tabs.
            Assert.IsFalse(result.Contains('\t'), $"expected space indents:\n{result}");
            StringAssert.Contains("    public void Run()", result);
        }

        [Test]
        public void TestCSharp_Format_IndentWithTabs()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-98171
            Code code = GetLanguage(LanguageSpec.CSharp).CreateCode(
@"public class Test
{
public void Run()
{
int x = 42;
}
}
");

            code.Language.Support.BeginSupport(code);
            string result = code.Language.Support.Format(SupportRequest.Empty(), code, new FormatOptions { IndentWithSpaces = false });
            code.Language.Support.EndSupport(code);

            StringAssert.Contains("\tpublic void Run()", result);
        }

        static IEnumerable<object[]> GetTestScripts() => GetTestScripts(@"cs\", "test_*.cs");

        static void EnsureTargetFramework(SourceBinary binary, TargetFramework framework)
        {
            const string ATTR = "System.Runtime.Versioning.TargetFrameworkAttribute";
            using var ms = new MemoryStream(binary.Data);
            using var asm = AssemblyDefinition.ReadAssembly(ms);
            string fwstr = asm.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == ATTR)?.ConstructorArguments[0].Value as string;
            // e.g. ".NETCoreApp,Version=v8.0"
            Assert.That(fwstr.StartsWith(framework.GetTargetFrameworkAttributeString()));
        }
    }
}
