using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Rhino.Testing.Fixtures;

using GH_IO.Serialization;

using Rhino;
using Rhino.Runtime.Code;
using Rhino.Runtime.Code.Execution;
using Rhino.Runtime.Code.Languages;
using Rhino.Runtime.Code.Diagnostics;

using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using GKP = Grasshopper.Kernel.Parameters;

using RhinoCodePlatform.GH;
using RhinoCodePlatform.GH.Context;
using LGH1 = RhinoCodePlatform.Rhino3D.Languages.GH1;
using ComponentConfigs = RhinoCodePlatform.GH.ScriptConfigs;

using RhinoCodePlatform.Rhino3D.Testing;
using RhinoCodePlatform.Rhino3D.Languages.GH1;

using GHP = RhinoCodePluginGH;

namespace RhinoCodePlatform.Rhino3D.Tests
{
    [TestFixture]
    public class Grasshopper1_Tests_Component : GH1ScriptFixture
    {
        [Test, InvokeOnUI]
        public void TestGH1_Component_ChangeLanguage()
        {
            IScriptObject script = GHP.Components.ScriptComponent.Create("Test", @"
#! python 3
import os
") as IScriptObject;

            Assert.True(LanguageSpec.Python3.Matches(script.LanguageSpec));

            script.Text = @"
// #! csharp
using System;
";

            Assert.True(LanguageSpec.CSharp.Matches(script.LanguageSpec));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ChangeLanguage_Specific()
        {
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"
#! python 3
import os
") as IScriptObject;

            Assert.True(LanguageSpec.Python3.Matches(script.LanguageSpec));

            script.Text = @"
// #! csharp
using System;
";

            Assert.False(LanguageSpec.CSharp.Matches(script.LanguageSpec));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ChangeLanguage_SetLanguageSpec()
        {
            IScriptObject script = GHP.Components.ScriptComponent.Create("Test", @"
#! python 3
import os
") as IScriptObject;

            script.LanguageSpec = LanguageSpec.CSharp;

            Assert.AreEqual(LanguageSpec.CSharp, script.LanguageSpec);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ChangeLanguage_SetLanguageSpec_Specific()
        {
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"
#! python 3
import os
") as IScriptObject;

            Assert.Throws<GHP.Components.LanguageReadonlyException>(() => script.LanguageSpec = LanguageSpec.CSharp);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Params_CaptureOutput()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;
            script.CaptureOutput = false;

            IGH_Component component = (IGH_Component)script;
            Assert.True(component.Params.Output[0].Name == "a");
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Params_ScriptInput()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;
            script.HasExternScript = true;

            IGH_Component component = (IGH_Component)script;
            Assert.True(component.Params.Input[0].Name == "script");
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Params_ScriptOutput()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;
            script.CaptureScript = true;

            IGH_Component component = (IGH_Component)script;
            Assert.True(component.Params.Output[0].Name == "script");
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3()
        {
            IScriptObject script = GHP.Components.Python3Component.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, u: int, v: Rhino.Geometry.Point3d):
        return u + v
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam input;
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();

            input = inputs[0];
            Assert.AreEqual("u", input.Name);
            Assert.AreEqual("int", input.ValueType.Name);
            Assert.IsTrue(input.IsOptional);

            input = inputs[1];
            Assert.AreEqual("v", input.Name);
            Assert.AreEqual("Point3d", input.ValueType.Name);
            Assert.IsTrue(input.IsOptional);

            // assert param converters
            IScriptParameter u_param = script.Inputs.ElementAt(0);
            IScriptParameter v_param = script.Inputs.ElementAt(1);

            Assert.True(u_param.Converter is LGH1.Converters.IntConverter);
            Assert.True(v_param.Converter is LGH1.Converters.Point3dConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python2()
        {
            IScriptObject script = GHP.Components.IronPython2Component.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, u, v):
        return u + v
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam input;
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();

            input = inputs[0];
            Assert.True(input.Name == "u");
            Assert.IsTrue(input.IsOptional);

            input = inputs[1];
            Assert.True(input.Name == "v");
            Assert.IsTrue(input.IsOptional);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int u, double v, ref Point3d w, ref Surface z)
    {
    }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam input;
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();

            input = inputs[0];
            Assert.AreEqual("u", input.Name);
            Assert.AreEqual("int", input.ValueType.Name);
            Assert.IsTrue(input.IsOptional);

            input = inputs[1];
            Assert.AreEqual("v", input.Name);
            Assert.AreEqual("double", input.ValueType.Name);
            Assert.IsTrue(input.IsOptional);

            // assert outputs
            ScriptParam[] outputs = script.Outputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("w", outputs[0].Name);
            Assert.AreEqual("Point3d", outputs[0].ValueType.Name);

            Assert.AreEqual("z", outputs[1].Name);
            Assert.AreEqual("Surface", outputs[1].ValueType.Name);

            // assert param converters
            IScriptParameter u_param = script.Inputs.ElementAt(0);
            IScriptParameter v_param = script.Inputs.ElementAt(1);
            IScriptParameter w_param = script.Outputs.ElementAt(0);
            IScriptParameter z_param = script.Outputs.ElementAt(1);

            Assert.True(u_param.Converter is LGH1.Converters.IntConverter);
            Assert.True(v_param.Converter is LGH1.Converters.DoubleConverter);
            Assert.True(w_param.Converter is LGH1.Converters.Point3dConverter);
            Assert.True(z_param.Converter is LGH1.Converters.SurfaceConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3_Empty()
        {
            IScriptObject script = GHP.Components.Python3Component.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self):
        return 0
";

            Assert.IsNotEmpty(script.Inputs);

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.IsFalse(script.HasErrors);
            Assert.IsEmpty(script.Inputs);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python2_Empty()
        {
            IScriptObject script = GHP.Components.IronPython2Component.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self):
        return 0
";

            Assert.IsNotEmpty(script.Inputs);

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.IsFalse(script.HasErrors);
            Assert.IsEmpty(script.Inputs);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_Empty()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
    }
}
";
            Assert.IsNotEmpty(script.Inputs);
            Assert.IsNotEmpty(script.Outputs);

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.IsFalse(script.HasErrors);
            Assert.IsEmpty(script.Inputs);
            Assert.IsEmpty(script.Outputs);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_OutToRef()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int x, out double a)
    {
        a = default;
    }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            string updatedText = script.Text;

            Assert.AreEqual(@"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int x, ref object a)
    {
        a = default;
    }
}
", EnsureCRLF(updatedText));
            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("x", inputs[0].Name);
            Assert.AreEqual("int", inputs[0].ValueType.Name);

            // assert outputs
            ScriptParam[] outputs = script.Outputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("a", outputs[0].Name);
            Assert.AreEqual("double", outputs[0].ValueType.Name);

            // assert param converters
            IScriptParameter x_param = script.Inputs.ElementAt(0);
            IScriptParameter a_param = script.Outputs.ElementAt(0);

            Assert.True(x_param.Converter is LGH1.Converters.IntConverter);
            Assert.True(a_param.Converter is LGH1.Converters.DoubleConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3_CorrectSelf()
        {
            IScriptObject script = GHP.Components.Python3Component.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript():
        return 0
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.IsTrue(script.Text.Contains("def RunScript(self)"));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python2_CorrectSelf()
        {
            IScriptObject script = GHP.Components.IronPython2Component.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript():
        return 0
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.IsTrue(script.Text.Contains("def RunScript(self)"));

        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3_Keep_Str_Hint()
        {
            // test python parameter changes does not overwrite 'str' hint
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return x + y
") as IScriptObject;

            // add hint to parameter 'x'
            IScriptParameter x_param = script.Inputs.ElementAt(0);
            IScriptParameter y_param = script.Inputs.ElementAt(1);
            x_param.Converter = new LGH1.Converters.PythonStringConverter();

            // update script with parameter changes
            script.ParamsApply();

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x: str, y: Rhino.Geometry.Point3d):
        return x + y.X
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("x", inputs[0].Name);
            Assert.AreEqual("string", inputs[0].ValueType.Name);

            Assert.AreEqual("y", inputs[1].Name);
            Assert.AreEqual("Point3d", inputs[1].ValueType.Name);

            // verify parameter converters
            Assert.True(x_param.Converter is LGH1.Converters.PythonStringConverter);
            Assert.True(y_param.Converter is LGH1.Converters.Point3dConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python2_Keep_Str_Hint()
        {
            // test python parameter changes does not overwrite 'str' hint
            IScriptObject script = GHP.Components.IronPython2Component.Create("Test", @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return x + y
") as IScriptObject;

            // add hint to parameter 'x'
            IScriptParameter x_param = script.Inputs.ElementAt(0);
            x_param.Converter = new LGH1.Converters.PythonStringConverter();

            // update script with parameter changes
            script.ParamsApply();

            // change the script
            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs
import math

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y, k):
        return x + y + k
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("x", inputs[0].Name);
            Assert.AreEqual("string", inputs[0].ValueType.Name);

            // verify parameter converters
            Assert.True(x_param.Converter is LGH1.Converters.PythonStringConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_Wiring()
        {
            // tests input and output wiring updates correctly when
            // script parameters change and we do not end up with
            // orphaned wiring on the upstream or downstream components
            var doc = new GH_Document();

            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;
            script.CaptureOutput = false;

            // wire up the ins and outs
            IGH_Component component = (IGH_Component)script;
            IGH_Param number_in = new Param_Number();
            IGH_Param param_in = component.Params.Input[0];
            IGH_Param param_out = component.Params.Output[0];
            IGH_Param number_out = new Param_Number();
            doc.Objects.Add(component);
            doc.Objects.Add(number_in);
            doc.Objects.Add(number_out);

            param_in.AddSource(number_in);
            number_out.AddSource(param_out);

            Assert.True(number_in.SourceCount == 0);
            Assert.True(param_in.SourceCount == 1);
            Assert.True(number_out.SourceCount == 1);

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int k)
    {
    }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // verify wiring
            IGH_Param param_in_k = component.Params.Input[0];
            Assert.True(param_in_k.SourceCount == 0);
            Assert.True(number_out.SourceCount == 0);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_DirectCast_Converter()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;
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
  private void RunScript(
	Rhino.UI.Gumball.GumballMode x,
	System.Text.Decoder y,
	ref object a)
  {
    a = null;
  }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("x", inputs[0].Name);
            Assert.AreEqual("GumballMode", inputs[0].ValueType.Name);

            Assert.AreEqual("y", inputs[1].Name);
            Assert.AreEqual("Decoder", inputs[1].ValueType.Name);

            // assert param converters
            IScriptParameter x_param = script.Inputs.ElementAt(0);
            IScriptParameter y_param = script.Inputs.ElementAt(1);

            Assert.True(x_param.Converter is LGH1.Converters.CastConverter);
            Assert.True(y_param.Converter is LGH1.Converters.CastConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_HasError()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test", @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int u)
    {
") as IScriptObject;

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.True(script.HasErrors);
        }

        [Test, InvokeOnUI, TestCaseSource(nameof(GetTestScript), new object[] { "gh1ui", "test_notkeepingvalue_rc8.8.ghx" })]
        public void TestGH1_Component_NotKeepingValue(string ghfile)
        {
            GH_Document ghdoc = Grasshopper.Instances.DocumentServer.AddDocument(ghfile, makeActive: true);

            ghdoc.Enabled = true;
            ghdoc.NewSolution(expireAllObjects: true);

            IGH_Param input = ((IGH_Param)ghdoc.Objects.FirstOrDefault(c => c.NickName == "Input"));
            ghdoc.RemoveObject(input, true);

            ghdoc.NewSolution(expireAllObjects: true);

            IGH_Param assert = ((IGH_Param)ghdoc.Objects.FirstOrDefault(c => c.NickName == "Assert"));
            Assert.IsFalse(assert.RuntimeMessages(GH_RuntimeMessageLevel.Error).Any());
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Python_DoesNotReset_Converter_Goo()
        {
            var converter = new LGH1.Converters.GooConverter();
            TestGH1_Component_Python_ResetConverter(converter, converter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Python_DoesNotReset_Converter_Dynamic()
        {
            var converter = new LGH1.Converters.PythonDynamicConverter();
            TestGH1_Component_Python_ResetConverter(converter, converter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Python_DoReset_Converter_Goo()
        {
            TestGH1_Component_Python_ResetConverter(new LGH1.Converters.GooConverter(),
                                                    new LGH1.Converters.PythonDynamicConverter(),
                                                    DefaultOverrideKind.OverrideToExpected);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Python_DoesNotReset_Converter_Float()
        {
            var converter = new LGH1.Converters.PythonFloatConverter();
            TestGH1_Component_Python_ResetConverter(converter, converter, DefaultOverrideKind.NoOverride);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Python_DoesNotReset_Converter_Point3d()
        {
            var converter = new LGH1.Converters.Point3dConverter();
            TestGH1_Component_Python_ResetConverter(converter, converter, DefaultOverrideKind.NoOverride);
        }

        enum DefaultOverrideKind { NoOverride, Override, OverrideToExpected, }

        static void TestGH1_Component_Python_ResetConverter(IParamValueConverter converter,
                                                            IParamValueConverter expected,
                                                            DefaultOverrideKind overrideKind = DefaultOverrideKind.Override)
        {
            IParamValueConverter defaultConverter = default;
            if (overrideKind > DefaultOverrideKind.NoOverride)
            {
                defaultConverter = LGH1.Grasshopper1.GetConfiguredPythonConverter();

                ComponentConfigs.Current.DefaultPythonHint =
                    overrideKind == DefaultOverrideKind.OverrideToExpected ? expected.Id.Id : converter.Id.Id;
            }

            // https://mcneel.myjetbrains.com/youtrack/issue/RH-82051
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"
a = str(type(x))
") as IScriptObject;

            IScriptParameter x_param = script.Inputs.ElementAt(0);
            x_param.Converter = converter;

            // build so there is a code to apply params to
            script.ReBuild();

            IGH_Component component = (IGH_Component)script;
            component.Params.RegisterOutputParam(new GHP.Parameters.ScriptVariableParam("z"));
            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            x_param = script.Inputs.ElementAt(0);
            Assert.IsInstanceOf(expected.GetType(), x_param.Converter);

            if (overrideKind > DefaultOverrideKind.NoOverride)
            {
                ComponentConfigs.Current.DefaultPythonHint = defaultConverter.Id.Id;
            }
        }

        [Test, InvokeOnUI, TestCaseSource(nameof(GetTestScript), new object[] { "gh1ui", "test_plugins_package_install_progress_single_rc8.10.ghx" }),
               TestCaseSource(nameof(GetTestScript), new object[] { "gh1ui", "test_plugins_package_install_progress_context_rc8.10.ghx" })]
        public void TestGH1_PublishedComponent_RestoreProgress(string ghfile)
        {
            // NOTE:
            // disable solutions to avoid new solution when adding document.
            // pass false to makeActive to avoid new solution when enabling solutions later.
            GH_Document.EnableSolutions = false;
            GH_Document ghdoc = Grasshopper.Instances.DocumentServer.AddDocument(ghfile, makeActive: false);
            IGH_Component component = (IGH_Component)ghdoc.Objects.First(c => c.NickName == "PTS");
            IScriptAttribute cattribs = (IScriptAttribute)component.Attributes;
            ProgressWatcher watcher = new(cattribs, new Regex(@"Successfully installed.+"));

            GH_Document.EnableSolutions = true;
            RhinoCode.ReportProgressToConsole = false;

            ghdoc.Enabled = true;
            ghdoc.NewSolution(expireAllObjects: true);

            RhinoCode.ReportProgressToConsole = true;

            Assert.IsTrue(watcher.Pass);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_InputNamedOutLine()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83087
            // input parameter with name starting with 'out' or 'ref' should be recognized
            // as input and not an output!
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(int outline, int reference, ref Point3d w)
    {
    }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("outline", inputs[0].Name);
            Assert.AreEqual("int", inputs[0].ValueType.Name);

            Assert.AreEqual("reference", inputs[1].Name);
            Assert.AreEqual("int", inputs[1].ValueType.Name);

            // assert outputs
            ScriptParam[] outputs = script.Outputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("w", outputs[0].Name);
            Assert.AreEqual("Point3d", outputs[0].ValueType.Name);

            // assert param converters
            IScriptParameter outline_param = script.Inputs.ElementAt(0);
            IScriptParameter reference_param = script.Inputs.ElementAt(1);
            IScriptParameter w_param = script.Outputs.ElementAt(0);

            Assert.True(outline_param.Converter is LGH1.Converters.IntConverter);
            Assert.True(reference_param.Converter is LGH1.Converters.IntConverter);
            Assert.True(w_param.Converter is LGH1.Converters.Point3dConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3_Multiline()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83124
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
") as IScriptObject;

            // build so there is a code to apply params to
            script.ReBuild();

            IGH_Component component = (IGH_Component)script;
            // create a few long parameters to push RunScript signature to become multiline
            // zui calls .VariableParameterMaintenance this automatically when parameter is added
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("z") { Access = GH_ParamAccess.list });
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("u") { Access = GH_ParamAccess.tree });
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("v") { Access = GH_ParamAccess.list });
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            Assert.AreEqual(@"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self,
            x,
            y,
            z: System.Collections.Generic.List[object],
            u: Grasshopper.DataTree[object],
            v: System.Collections.Generic.List[object]):
        return
", EnsureCRLF(script.Text));

            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("w"));
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            Assert.AreEqual(@"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self,
            x,
            y,
            z: System.Collections.Generic.List[object],
            u: Grasshopper.DataTree[object],
            v: System.Collections.Generic.List[object],
            w):
        return
", EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3_Multiline_ConvertToScriptInstance()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-83124
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"

") as IScriptObject;

            // build so there is a code to apply params to
            script.ReBuild();

            IGH_Component component = (IGH_Component)script;
            // create a few long parameters to push RunScript signature to become multiline
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("z") { Access = GH_ParamAccess.list });
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("u") { Access = GH_ParamAccess.tree });
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("v") { Access = GH_ParamAccess.list });

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.Text = @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
";

            // build so there is a code to apply params to
            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(@"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self,
            x,
            y,
            z: System.Collections.Generic.List[object],
            u: Grasshopper.DataTree[object],
            v: System.Collections.Generic.List[object]):
        return
", EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsExtract()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-84020

            IGH_Param param;

            param = new LGH1.Converters.GooConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_GenericObject>(param);

            param = new LGH1.Converters.BooleanConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Boolean>(param);

            param = new LGH1.Converters.IntConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Integer>(param);

            param = new LGH1.Converters.StringConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_String>(param);

            param = new LGH1.Converters.AnyStringConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_String>(param);

            param = new LGH1.Converters.PythonStringConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_String>(param);

            param = new LGH1.Converters.PythonFloatConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Number>(param);

            param = new LGH1.Converters.DoubleConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Number>(param);

            param = new LGH1.Converters.ComplexConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Complex>(param);

            param = new LGH1.Converters.DateTimeConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Time>(param);

            param = new LGH1.Converters.ColorConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Colour>(param);

            param = new LGH1.Converters.FilePathConverter(new Uri(@"C:\test.file")).CreateParameter();
            Assert.IsInstanceOf<GKP.Param_FilePath>(param);

            param = new LGH1.Converters.Point3dConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Point>(param);

            param = new LGH1.Converters.Point3dListConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Point>(param);

            param = new LGH1.Converters.Vector3dConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Vector>(param);

            param = new LGH1.Converters.PlaneConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Plane>(param);

            param = new LGH1.Converters.IntervalConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Interval>(param);

            param = new LGH1.Converters.UVIntervalConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Interval2D>(param);

            param = new LGH1.Converters.GuidConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Guid>(param);

            param = new LGH1.Converters.BoxConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Box>(param);

            param = new LGH1.Converters.TransformConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Transform>(param);

            param = new LGH1.Converters.LineConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Line>(param);

            param = new LGH1.Converters.CircleConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Circle>(param);

            param = new LGH1.Converters.ArcConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Arc>(param);

            param = new LGH1.Converters.CurveConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Curve>(param);

            param = new LGH1.Converters.PolylineConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Curve>(param);

            param = new LGH1.Converters.Rectangle3dConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Rectangle>(param);

            param = new LGH1.Converters.MeshConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Mesh>(param);

            param = new LGH1.Converters.SurfaceConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Surface>(param);

            param = new LGH1.Converters.ExtrusionConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Extrusion>(param);

            param = new LGH1.Converters.SubDConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_SubD>(param);

            param = new LGH1.Converters.BrepConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Brep>(param);

            param = new LGH1.Converters.PointCloudConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_PointCloud>(param);

            param = new LGH1.Converters.GeometryBaseConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Geometry>(param);

            param = new LGH1.Converters.HatchConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Hatch>(param);

            param = new LGH1.Converters.TextEntityConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_TextEntity>(param);

            param = new LGH1.Converters.TextDotConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_TextDot>(param);

            param = new LGH1.Converters.LeaderConverter().CreateParameter();
            Assert.IsInstanceOf<GKP.Param_Leader>(param);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_Empty_WithParentsInCode()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript()
    {
        using MemoryMappedFile mmf = MemoryMappedFile.OpenExisting(""TestCommandArgsGH"");
        using MemoryMappedViewStream stream = mmf.CreateViewStream();
        BinaryWriter writer = new BinaryWriter(stream);
        writer.Write(Encoding.UTF8.GetBytes(""TRUE\n""));
    }
}
";
            Assert.IsNotEmpty(script.Inputs);
            Assert.IsNotEmpty(script.Outputs);

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            Assert.IsFalse(script.HasErrors);
            Assert.IsEmpty(script.Inputs);
            Assert.IsEmpty(script.Outputs);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_Multiline()
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;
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
  private void RunScript(
	Rhino.UI.Gumball.GumballMode x,
	List<int> y,
	ref object a)
  {
    a = null;
  }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("x", inputs[0].Name);
            Assert.AreEqual("GumballMode", inputs[0].ValueType.Name);

            Assert.AreEqual("y", inputs[1].Name);
            Assert.AreEqual("List<int>", inputs[1].ValueType.Name);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_RunScriptIndent()
        {
            // https://github.com/mcneel/rhino/commit/1a06f12095ac2031197a3e264a0e89588e24ff39
            // https://github.com/mcneel/rhino/commit/0b1febc688eab7680746f6452e98d41ecda80aad
            // RunScript now follows script indentation: https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            // change the script
            script.Text = @"using System;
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
    private void RunScript(object x, object y, object z, ref object a)
    {
    }
}
";

            script.ParamsCollect();

            IScriptParameter x_param = script.Inputs.ElementAt(0);
            x_param.Access = ScriptParamAccess.Tree;

            IScriptParameter y_param = script.Inputs.ElementAt(1);
            y_param.Access = ScriptParamAccess.Tree;

            script.ParamsApply();

            Assert.AreEqual(@"using System;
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
    private void RunScript(
        DataTree<object> x,
        DataTree<object> y,
        object z,
        ref object a)
    {
    }
}
", script.Text);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptComments_Unchanged()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // when the signature already matches the component parameters, the
            // text is left untouched so comments and their alignment survive
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            const string SOURCE = @"using System;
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
    private void RunScript(
        object x,       // input x
        object y,       // input y
        object z,
        ref object a)
    {
        a = null;
    }
}
";
            script.Text = SOURCE;

            script.ReBuild();
            script.ParamsCollect();
            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(SOURCE), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptComments_TrailingComments()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // inline comments trailing a parameter must be carried over when the
            // signature is regenerated. comments are matched to parameters by name
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
    private void RunScript(
        object x,       // input x
        object y,       // input y
        object z,
        ref object a)
    {
        a = null;
    }
}
";

            script.ReBuild();
            script.ParamsCollect();

            IGH_Component component = (IGH_Component)script;
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("w") { Access = GH_ParamAccess.list });

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
    private void RunScript(
        object x, // input x
        object y, // input y
        object z,
        List<object> w,
        ref object a)
    {
        a = null;
    }
}
"), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptComments_LeadingComments()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // comments on the lines before a parameter must stay on their own
            // lines above that parameter. both line and block comments are kept
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
    private void RunScript(
        // first input
        object x,
        /* second input */
        object y,
        ref object a)
    {
        a = null;
    }
}
";

            script.ReBuild();
            script.ParamsCollect();

            IGH_Component component = (IGH_Component)script;
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("w") { Access = GH_ParamAccess.list });

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
    private void RunScript(
        // first input
        object x,
        /* second input */
        object y,
        List<object> w,
        ref object a)
    {
        a = null;
    }
}
"), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptComments_LastParam()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // a comment on the last parameter would swallow the closing parenthesis
            // so the parenthesis is pushed to its own line
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
    private void RunScript(
        object x,
        object y,
        ref object a  // the output
        )
    {
        a = null;
    }
}
";

            script.ReBuild();
            script.ParamsCollect();

            IGH_Component component = (IGH_Component)script;
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("w") { Access = GH_ParamAccess.list });

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
    private void RunScript(
        object x,
        object y,
        List<object> w,
        ref object a // the output
        )
    {
        a = null;
    }
}
"), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptIndent_TwoSpace()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // multiline signature follows the indentation of the RunScript line.
            // parameters are indented one level deeper i.e. the method indent doubled
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
  private void RunScript(object x, object y, object z, ref object a)
  {
  }
}
";

            script.ParamsCollect();

            // long parameter types push the signature past the max width
            script.Inputs.ElementAt(0).Access = ScriptParamAccess.Tree;
            script.Inputs.ElementAt(1).Access = ScriptParamAccess.Tree;

            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
  private void RunScript(
    DataTree<object> x,
    DataTree<object> y,
    object z,
    ref object a)
  {
  }
}
"), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptIndent_Tabs()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // indentation style of the script is followed. tabs stay tabs.
            // '~' marks a tab character so the expected text stays readable here
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
~private void RunScript(object x, object y, object z, ref object a)
~{
~}
}
".Replace("~", "\t");

            script.ParamsCollect();

            // long parameter types push the signature past the max width
            script.Inputs.ElementAt(0).Access = ScriptParamAccess.Tree;
            script.Inputs.ElementAt(1).Access = ScriptParamAccess.Tree;

            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
~private void RunScript(
~~DataTree<object> x,
~~DataTree<object> y,
~~object z,
~~ref object a)
~{
~}
}
".Replace("~", "\t")), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptIndent_NoIndent()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // there is no indentation to follow when RunScript sits at column zero
            // so parameters fall back to two tabs.
            // '~' marks a tab character so the expected text stays readable here
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
private void RunScript(object x, object y, object z, ref object a)
{
}
}
";

            script.ParamsCollect();

            // long parameter types push the signature past the max width
            script.Inputs.ElementAt(0).Access = ScriptParamAccess.Tree;
            script.Inputs.ElementAt(1).Access = ScriptParamAccess.Tree;

            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
private void RunScript(
~~DataTree<object> x,
~~DataTree<object> y,
~~object z,
~~ref object a)
{
}
}
".Replace("~", "\t")), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_RunScriptIndent_CommentsForceMultiline()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // a short signature is normally kept on one line. carrying comments
            // forces one parameter per line, indented per the script style
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            script.Text = @"using System;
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
  private void RunScript(object x /* the x */, object y, ref object a)
  {
  }
}
";

            script.ReBuild();
            script.ParamsCollect();

            IGH_Component component = (IGH_Component)script;
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("z"));

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(EnsureCRLF(@"using System;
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
  private void RunScript(
    object x, /* the x */
    object y,
    object z,
    ref object a)
  {
  }
}
"), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_Python3_Multiline_TwoSpaceIndent()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            // continuation lines of a multiline RunScript follow the indentation
            // style detected in the script. here the script indents with 2 spaces
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
  def RunScript(self, x, y):
    return
") as IScriptObject;

            // build so there is a code to apply params to
            script.ReBuild();

            IGH_Component component = (IGH_Component)script;
            // create a few long parameters to push RunScript signature to become multiline
            // zui calls .VariableParameterMaintenance this automatically when parameter is added
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("z") { Access = GH_ParamAccess.list });
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("u") { Access = GH_ParamAccess.tree });
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("v") { Access = GH_ParamAccess.list });
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            Assert.AreEqual(EnsureCRLF(@"
import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
  def RunScript(self,
      x,
      y,
      z: System.Collections.Generic.List[object],
      u: Grasshopper.DataTree[object],
      v: System.Collections.Generic.List[object]):
    return
"), EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI, TestCaseSource(nameof(GetTestScript), new object[] { "gh1ui", "test_csharp_runScriptAsync_rc8.15.ghx" })]
        public void TestGH1_Component_RunScript_CSharp_Async(string ghfile)
        {
            Test_ScriptWithWait(new Uri(ghfile), 3);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_AsyncRunScript_CompileError()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85144
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(int u, double v, ref Point3d w, ref Surface z)
    {
    }
}
";
            script.ReBuild();

            Assert.IsTrue(script.TryGetCode(out Code code));
            CompileException ex = Assert.Throws<CompileException>(() => code.Build(new BuildContext()));
            Diagnostic d = ex.Diagnosis.OrderBy(d => d.Severity).First();
            Assert.AreEqual(DiagnosticSeverity.Error, d.Severity);
            Assert.IsTrue(d.Message.Contains("Async methods cannot have ref, in or out parameters"));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsCollect_CSharp_AsyncRunScript()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85144
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test") as IScriptObject;

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(int u, double v)
    {
    }
}
";

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();

            // assert inputs
            ScriptParam[] inputs = script.Inputs.Select(i => i.CreateScriptParam()).ToArray();
            Assert.AreEqual("u", inputs[0].Name);
            Assert.AreEqual("int", inputs[0].ValueType.Name);

            Assert.AreEqual("v", inputs[1].Name);
            Assert.AreEqual("double", inputs[1].ValueType.Name);

            // assert param converters
            IScriptParameter u_param = script.Inputs.ElementAt(0);
            IScriptParameter v_param = script.Inputs.ElementAt(1);

            Assert.True(u_param.Converter is LGH1.Converters.IntConverter);
            Assert.True(v_param.Converter is LGH1.Converters.DoubleConverter);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_AsyncRunScript()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85144
            // RunScript now follows script indentation: https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(object x, object y)
    {
    }
}
";

            script.ReBuild();
            script.ParamsCollect();

            IGH_Component component = (IGH_Component)script;
            // create a few long parameters to push RunScript signature to become multiline
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("z") { Access = GH_ParamAccess.list });

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(@"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(
        object x,
        object y,
        System.Collections.Generic.List<object> z)
    {
    }
}
", EnsureCRLF(script.Text));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_ParamsApply_CSharp_AsyncRunScript_CompileError()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-85144
            // RunScript now follows script indentation: https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test");

            // change the script
            script.Text = @"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(object x, object y, ref object a)
    {
    }
}
";

            script.ReBuild();
            script.ParamsCollect();

            IGH_Component component = (IGH_Component)script;
            // create a few long parameters to push RunScript signature to become multiline
            component.Params.RegisterInputParam(new GHP.Parameters.ScriptVariableParam("z") { Access = GH_ParamAccess.list });

            // zui calls this automatically when parameter is added
            ((IGH_VariableParameterComponent)component).VariableParameterMaintenance();

            script.ReBuild();
            script.ParamsApply();

            Assert.AreEqual(@"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(
        object x,
        object y,
        System.Collections.Generic.List<object> z,
        ref object a)
    {
    }
}
", EnsureCRLF(script.Text));

            Assert.IsTrue(script.TryGetCode(out Code code));
            code.ExpireCache();

            script.ReBuild();

            CompileException ex = Assert.Throws<CompileException>(() => code.Build(new BuildContext()));
            Diagnostic d = ex.Diagnosis.OrderBy(d => d.Severity).First();
            Assert.AreEqual(DiagnosticSeverity.Error, d.Severity);
            Assert.IsTrue(d.Message.Contains("Async methods cannot have ref, in or out parameters"));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_EmptyScriptAndParams_CSharp()
        {
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test", emptyScript: true);

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual(string.Empty, source);
            Assert.IsEmpty(c.Params.Input);
            Assert.IsEmpty(c.Params.Output);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_DefaultScriptAndParams_CSharp()
        {
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test");

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual(@"// Grasshopper Script Instance
#region Usings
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

    private void RunScript(object x, object y, out object a)
    {
        // Write your logic here
        a = null;
    }
}
".ReplaceLineEndings(), source);

            Assert.AreEqual(2, c.Params.Input.Count);
            Assert.AreEqual(2, c.Params.Output.Count);

            GHP.Parameters.ScriptVariableParam vp;

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Input[0];
            Assert.AreEqual("x", vp.VariableName);

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Input[1];
            Assert.AreEqual("y", vp.VariableName);

            Param_String outp = (Param_String)c.Params.Output[0];
            Assert.AreEqual("out", outp.NickName);

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Output[1];
            Assert.AreEqual("a", vp.VariableName);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_CustomScriptAndParams_CSharp()
        {
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test", "using System;", emptyParams: true);

            GHP.Parameters.ScriptVariableParam p;

            p = new GHP.Parameters.ScriptVariableParam("first")
            {
                PrettyName = "First Input",
                ToolTip = "This is the first input",
                Optional = true,
                AllowTreeAccess = true,
            };
            p.CreateAttributes();
            c.Params.Input.Add(p);

            p = new GHP.Parameters.ScriptVariableParam("second")
            {
                PrettyName = "Second Input",
                ToolTip = "This is the second input",
                Optional = true,
                AllowTreeAccess = true,
            };
            p.CreateAttributes();
            c.Params.Input.Add(p);

            p = new GHP.Parameters.ScriptVariableParam("output")
            {
                Hidden = true
            };
            p.CreateAttributes();
            c.Params.Output.Add(p);

            c.Params.OnParametersChanged();
            c.VariableParameterMaintenance();

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual("using System;", source);

            Assert.AreEqual(2, c.Params.Input.Count);
            Assert.AreEqual(1, c.Params.Output.Count);

            GHP.Parameters.ScriptVariableParam vp;

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Input[0];
            Assert.AreEqual("first", vp.VariableName);

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Input[1];
            Assert.AreEqual("second", vp.VariableName);

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Output[0];
            Assert.AreEqual("output", vp.VariableName);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_CustomScriptAndParamsFromScript_CSharp()
        {
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test", @"using System;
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
    private void RunScript(double x, Point3d z, ref object result)
    {
    }
}
", emptyParams: true);

            c.SetParametersFromScript();

            Assert.AreEqual(2, c.Params.Input.Count);
            Assert.AreEqual(1, c.Params.Output.Count);

            GHP.Parameters.ScriptVariableParam vp;

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Input[0];
            Assert.AreEqual("x", vp.VariableName);
            Assert.AreEqual("double", vp.TypeHints.GetSelected().TypeName);

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Input[1];
            Assert.AreEqual("z", vp.VariableName);
            Assert.AreEqual("Point3d", vp.TypeHints.GetSelected().TypeName);

            vp = (GHP.Parameters.ScriptVariableParam)c.Params.Output[0];
            Assert.AreEqual("result", vp.VariableName);
            Assert.AreEqual("No Type Hint", vp.TypeHints.GetSelected().TypeName);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_CustomScriptAndParamsToScript_CSharp()
        {
            // RunScript now follows script indentation: https://mcneel.myjetbrains.com/youtrack/issue/RH-94747
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test", @"using System;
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
    private void RunScript(double x, Point3d z, ref object result)
    {
    }
}
", emptyParams: true);

            GHP.Parameters.ScriptVariableParam p;

            p = new GHP.Parameters.ScriptVariableParam("first")
            {
                PrettyName = "First Input",
                ToolTip = "This is the first input",
                Optional = true,
                AllowTreeAccess = true,
                Access = GH_ParamAccess.list,
            };
            p.TypeHints.Select(typeof(double));
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("second")
            {
                PrettyName = "Second Input",
                ToolTip = "This is the second input",
                Optional = true,
                AllowTreeAccess = true,
            };
            p.TypeHints.Select("Point3dList");
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("output")
            {
                Hidden = true
            };
            p.CreateAttributes();
            c.Params.RegisterOutputParam(p);

            c.VariableParameterMaintenance();
            c.UsingScriptOutputParam = true;
            c.SetParametersToScript();

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual(@"using System;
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
    private void RunScript(
        List<double> first,
        Rhino.Collections.Point3dList second,
        ref object output)
    {
    }
}
", EnsureCRLF(source));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_CustomScriptAndParamsToScript_Python3()
        {
            GHP.Components.Python3Component c = GHP.Components.Python3Component.Create("Test", @"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
", emptyParams: true);

            GHP.Parameters.ScriptVariableParam p;

            p = new GHP.Parameters.ScriptVariableParam("first")
            {
                PrettyName = "First Input",
                ToolTip = "This is the first input",
                Optional = true,
                AllowTreeAccess = true,
                Access = GH_ParamAccess.list,
            };
            p.TypeHints.Select(typeof(double));
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("second")
            {
                PrettyName = "Second Input",
                ToolTip = "This is the second input",
                Optional = true,
                AllowTreeAccess = true,
            };
            p.TypeHints.Select("Point3dList");
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("output")
            {
                Hidden = true
            };
            p.CreateAttributes();
            c.Params.RegisterOutputParam(p);

            c.VariableParameterMaintenance();
            c.UsingScriptOutputParam = true;
            c.SetParametersToScript();

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual(@"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self,
            first: System.Collections.Generic.List[float],
            second: Rhino.Collections.Point3dList):
        return
", EnsureCRLF(source));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_CustomScriptAndParamsToScript_Python3_MarshInputs()
        {
            GHP.Components.Python3Component c = GHP.Components.Python3Component.Create("Test", @"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
", emptyParams: true);

            GHP.Parameters.ScriptVariableParam p;

            p = new GHP.Parameters.ScriptVariableParam("first")
            {
                PrettyName = "First Input",
                ToolTip = "This is the first input",
                Optional = true,
                AllowTreeAccess = true,
                Access = GH_ParamAccess.list,
            };
            p.TypeHints.Select(typeof(double));
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("second")
            {
                PrettyName = "Second Input",
                ToolTip = "This is the second input",
                Optional = true,
                AllowTreeAccess = true,
            };
            p.TypeHints.Select("Point3dList");
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("output")
            {
                Hidden = true
            };
            p.CreateAttributes();
            c.Params.RegisterOutputParam(p);

            c.VariableParameterMaintenance();
            c.UsingScriptOutputParam = true;
            c.MarshInputs = true;
            c.SetParametersToScript();

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual(@"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, first: list[float], second: Rhino.Collections.Point3dList):
        return
", EnsureCRLF(source));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_CustomScriptAndParamsToScript_Python2()
        {
            GHP.Components.IronPython2Component c = GHP.Components.IronPython2Component.Create("Test", @"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
", emptyParams: true);

            GHP.Parameters.ScriptVariableParam p;

            p = new GHP.Parameters.ScriptVariableParam("first")
            {
                PrettyName = "First Input",
                ToolTip = "This is the first input",
                Optional = true,
                AllowTreeAccess = true,
                Access = GH_ParamAccess.list,
            };
            p.TypeHints.Select(typeof(double));
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("second")
            {
                PrettyName = "Second Input",
                ToolTip = "This is the second input",
                Optional = true,
                AllowTreeAccess = true,
            };
            p.TypeHints.Select("Point3dList");
            p.CreateAttributes();
            c.Params.RegisterInputParam(p);

            p = new GHP.Parameters.ScriptVariableParam("output")
            {
                Hidden = true
            };
            p.CreateAttributes();
            c.Params.RegisterOutputParam(p);

            c.VariableParameterMaintenance();
            c.UsingScriptOutputParam = true;
            c.SetParametersToScript();

            Assert.IsTrue(c.TryGetSource(out string source));
            Assert.AreEqual(@"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, first, second):
        return
", EnsureCRLF(source));
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_IsSDKMode_CSharp()
        {
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test", @"using System;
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
    private void RunScript(double x, Point3d z, ref object result)
    {
    }
}
", emptyParams: true);

            Assert.IsTrue(c.IsSDKMode);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_IsNotSDKMode_CSharp()
        {
            GHP.Components.CSharpComponent c = GHP.Components.CSharpComponent.Create("Test", "using System;", emptyParams: true);

            Assert.IsFalse(c.IsSDKMode);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_IsSDKMode_Python3()
        {
            GHP.Components.Python3Component c = GHP.Components.Python3Component.Create("Test", @"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
", emptyParams: true);

            Assert.IsTrue(c.IsSDKMode);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_IsNotSDKMode_Python3()
        {
            GHP.Components.Python3Component c = GHP.Components.Python3Component.Create("Test", "import System", emptyParams: true);

            Assert.IsFalse(c.IsSDKMode);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_IsSDKMode_Python2()
        {
            GHP.Components.IronPython2Component c = GHP.Components.IronPython2Component.Create("Test", @"import System
import Rhino
import Grasshopper

import rhinoscriptsyntax as rs

class MyComponent(Grasshopper.Kernel.GH_ScriptInstance):
    def RunScript(self, x, y):
        return
", emptyParams: true);

            Assert.IsTrue(c.IsSDKMode);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_CreateAPI_IsNotSDKMode_Python2()
        {
            GHP.Components.IronPython2Component c = GHP.Components.IronPython2Component.Create("Test", "import System", emptyParams: true);

            Assert.IsFalse(c.IsSDKMode);
        }

        static IEnumerable<TestCaseData> GetConflictingNamespaceTestCases()
        {
            yield return new(@"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(System.Drawing.Color u, double v)
    {
    }
}
",
@"
using System;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(System.Drawing.Color u, double v)
    {
    }
}
")
            { TestName = "TestGH1_Component_ParamsCollect_CSharp_ConflictingNamespaces_SystemDrawingColor_Long" };

            yield return new(@"
using System;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(System.Drawing.Color u, double v)
    {
    }
}
",
@"
using System;
using System.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(Color u, double v)
    {
    }
}
")
            { TestName = "TestGH1_Component_ParamsCollect_CSharp_ConflictingNamespaces_SystemDrawingColor_Short" };

            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86380
            yield return new(@"
using System;
using System.Drawing;
using Eto.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(System.Drawing.Color u, double v)
    {
    }
}
",
@"
using System;
using System.Drawing;
using Eto.Drawing;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private async void RunScript(System.Drawing.Color u, double v)
    {
    }
}
")
            { TestName = "TestGH1_Component_ParamsCollect_CSharp_ConflictingNamespaces_SystemDrawingColor_LongEto" };
        }

        [Test, InvokeOnUI, TestCaseSource(nameof(GetConflictingNamespaceTestCases))]
        public void TestGH1_Component_ParamsCollect_CSharp_ConflictingNamespaces(string source, string expected)
        {
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test", source);

            // collect parameters from RunScript and apply to component
            script.ParamsCollect();
            Assert.AreEqual(expected, script.Text);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Params_UnwrapData_Default()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            // output parameters unwrap collections by default
            var param = new GHP.Parameters.ScriptVariableParam("a");
            Assert.IsTrue(param.ExpandsItems);

            // flag carries into the shared script parameter model
            ScriptParam sparam = ((IScriptParameter)param).CreateScriptParam();
            Assert.IsTrue(sparam.Expands ?? false);

            param.ExpandsItems = false;
            sparam = ((IScriptParameter)param).CreateScriptParam();
            Assert.IsFalse(sparam.Expands ?? true);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Params_UnwrapData_Archive()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            // 'ExpandsItems' is only written to the archive when unwrapping is off
            var defaultChunk = new GH_LooseChunk("param");
            var sv1 = new GHP.Parameters.ScriptVariableParam("a");
            sv1.CreateAttributes();
            sv1.Write(defaultChunk);
            Assert.IsFalse(defaultChunk.ItemExists("ExpandsItems"));

            // archives without the key (older archives) must default to unwrapping on
            var fresh = new GHP.Parameters.ScriptVariableParam("a");
            fresh.Read(defaultChunk);
            Assert.IsTrue(fresh.ExpandsItems);

            // unwrap-off round-trips
            var offChunk = new GH_LooseChunk("param");
            var sv2 = new GHP.Parameters.ScriptVariableParam("a") { ExpandsItems = false };
            sv2.CreateAttributes();
            sv2.Write(offChunk);
            Assert.IsTrue(offChunk.ItemExists("ExpandsItems"));

            fresh = new GHP.Parameters.ScriptVariableParam("a");
            fresh.Read(offChunk);
            Assert.IsFalse(fresh.ExpandsItems);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Execute_UnwrapData_Python3_Dict()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            // by default a dictionary assigned to an output is unwrapped into its keys.
            // when 'Unwrap Data' is off, the dictionary must pass through as a single item.
            // python defaults to guid marshalling so this exercises the GuidMarshOut converter
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"a = {'x': 1, 'y': 2}");
            script.CaptureOutput = false;
            script.MarshOutputs = true;

            IGH_Component component = (IGH_Component)script;
            var doc = new GH_Document();
            doc.Objects.Add(component);
            doc.Enabled = true;

            doc.NewSolution(expireAllObjects: true);

            IList data;
            GHP.Parameters.ScriptVariableParam a_param = (GHP.Parameters.ScriptVariableParam)component.Params.Output[0];
            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(2, data.Count);

            a_param.ExpandsItems = false;
            doc.NewSolution(expireAllObjects: true);

            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(1, data.Count);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Execute_UnwrapData_Python3_List()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            IScriptObject script = GHP.Components.Python3Component.Create("Test", @"a = [1, 2, 3]");
            script.CaptureOutput = false;
            script.MarshOutputs = true;

            IGH_Component component = (IGH_Component)script;
            var doc = new GH_Document();
            doc.Objects.Add(component);
            doc.Enabled = true;

            doc.NewSolution(expireAllObjects: true);

            IList data;
            GHP.Parameters.ScriptVariableParam a_param = (GHP.Parameters.ScriptVariableParam)component.Params.Output[0];
            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(3, data.Count);

            a_param.ExpandsItems = false;
            doc.NewSolution(expireAllObjects: true);

            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(1, data.Count);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Execute_UnwrapData_Python2_Dict()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            // by default a dictionary assigned to an output is unwrapped into its keys.
            // when 'Unwrap Data' is off, the dictionary must pass through as a single item.
            // python defaults to guid marshalling so this exercises the GuidMarshOut converter
            IScriptObject script = GHP.Components.IronPython2Component.Create("Test", @"a = {'x': 1, 'y': 2}");
            script.CaptureOutput = false;
            script.MarshOutputs = true;

            IGH_Component component = (IGH_Component)script;
            var doc = new GH_Document();
            doc.Objects.Add(component);
            doc.Enabled = true;

            doc.NewSolution(expireAllObjects: true);

            IList data;
            GHP.Parameters.ScriptVariableParam a_param = (GHP.Parameters.ScriptVariableParam)component.Params.Output[0];
            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(2, data.Count);

            a_param.ExpandsItems = false;
            doc.NewSolution(expireAllObjects: true);

            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(1, data.Count);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Execute_UnwrapData_Python2_List()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            IScriptObject script = GHP.Components.IronPython2Component.Create("Test", @"a = [1, 2, 3]");
            script.CaptureOutput = false;
            script.MarshOutputs = true;

            IGH_Component component = (IGH_Component)script;
            var doc = new GH_Document();
            doc.Objects.Add(component);
            doc.Enabled = true;

            doc.NewSolution(expireAllObjects: true);

            IList data;
            GHP.Parameters.ScriptVariableParam a_param = (GHP.Parameters.ScriptVariableParam)component.Params.Output[0];
            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(3, data.Count);

            a_param.ExpandsItems = false;
            doc.NewSolution(expireAllObjects: true);

            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(1, data.Count);
        }

        [Test, InvokeOnUI]
        public void TestGH1_Component_Execute_UnwrapData_CSharp_Dictionary()
        {
            // https://mcneel.myjetbrains.com/youtrack/issue/RH-86062
            // a .NET type implementing IDictionary assigned to an output must pass
            // through as a single item when 'Unwrap Data' is off.
            // csharp defaults to no guid marshalling so this exercises the ExpandConverter
            IScriptObject script = GHP.Components.CSharpComponent.Create("Test", @"
using System;
using System.Collections.Generic;

using Rhino;
using Rhino.Geometry;

using Grasshopper;
using Grasshopper.Kernel;

public class Script_Instance : GH_ScriptInstance
{
    private void RunScript(object x, object y, out object a)
    {
        a = new Dictionary<string, object> { [""u""] = 1, [""v""] = 2, [""w""] = 3 };
    }
}
") as IScriptObject;
            script.CaptureOutput = false;

            IGH_Component component = (IGH_Component)script;
            var doc = new GH_Document();
            doc.Objects.Add(component);
            doc.Enabled = true;

            doc.NewSolution(expireAllObjects: true);

            IList data;
            GHP.Parameters.ScriptVariableParam a_param = (GHP.Parameters.ScriptVariableParam)component.Params.Output[0];
            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(3, data.Count);

            a_param.ExpandsItems = false;
            doc.NewSolution(expireAllObjects: true);

            Assert.AreEqual(1, a_param.VolatileData.PathCount);
            data = a_param.VolatileData.get_Branch(0);
            Assert.AreEqual(1, data.Count);
        }

        static string EnsureCRLF(string input) => input.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
    }
}
