# -*- coding: utf-8 -*-
# Writes the .csproj files of the two plugins (Publication Readiness, and its several-projects fork)
# and of the test host, with the same list of shared sources.
# Run after adding a source file:  python tools/make_projects.py
import os
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
BS = '\\'

# The scanner and the one-project window (folder ReadinessPlugin), shared by everything.
OWN = ["Model.cs", "IReadinessSource.cs", "BookFiles.cs", "BookText.cs", "Strings.cs", "Scanner.cs",
       "SectionsText.cs", "SectionsStatus.cs", "SectionsTools.cs", "Adapters.cs", "Snapshot.cs",
       "HtmlExport.cs", "ReadinessForm.cs", "BookChoice.cs", "BookChooserForm.cs",
       "SectionsPhils.cs", "SectionsPlan.cs", "AdviceMarks.cs", "PcApp.cs", "TranslationPriorities.cs", "RunChoice.cs", "ParatextTerms.cs", "WrapTip.cs", "SettingsHistory.cs"]
# Paratext access (needs PluginInterfaces): both plugins, not the test host.
PARATEXT = ["ParatextSource.cs", "ParatextOpen.cs", "ParatextProgress.cs"]
# The several-projects fork (folder ProjectsPlugin): its window, the spreadsheet.
MULTI = ["XlsxWriter.cs", "ReadinessSheet.cs", "ProjectsForm.cs"]
LINKED = [
    ("Project_Settings/ProjectSettingsPlugin", ["SettingsFile.cs", "LdmlFile.cs", "StyleSheets.cs", "UsfmTextTokens.cs", "PunctuationUsage.cs", "CharacterUsage.cs"], "ProjectSettings"),
    ("Marker_Spaces/MarkerSpacesPlugin", ["IBookSource.cs", "MarkerSpaceScanner.cs", "ProjectScan.cs", "ScanOptions.cs", "StyleSheets.cs"], "MarkerSpaces"),
    ("Numbered_Book_Titles/NumberedBookTitlesPlugin", ["IBookSource.cs", "TitleScanner.cs"], "NumberedBookTitles"),
    ("Special_Features/SpecialFeaturesPlugin", ["AddedPlaces.cs", "Categories.cs", "Feature.cs", "FeatureCatalog.cs", "FeatureScanner.cs", "FeatureSession.cs", "IBookSource.cs", "ScanOptions.cs", "Strings.cs"], "SpecialFeatures"),
    ("Phils_Checks/PhilsChecksPlugin", ["RtfViewer.cs"], "Shared"),
    # Project Checker's C# versions of the CMS checks ("Phil's tools" section); PcApp.cs stands in for its WPF App.
    ("Project_Checker/ProjectChecker", ["Checks/" + f for f in ["CapVerseCheck.cs", "CheckBase.cs", "CheckRegistry.cs", "ColonCheck.cs",
        "FiguresCheck.cs", "FootnotesCheck.cs", "ICheck.cs", "MarkerSpaceCheck.cs", "MidCapCheck.cs", "NestedStylesCheck.cs",
        "QErrorsCheck.cs", "QuotesCheck.cs", "RefWithoutMarkersCheck.cs", "SectionsCheck.cs", "ShortVerse1Check.cs",
        "TitlesCheck.cs", "TocCheck.cs"]]
     + ["Models/" + f for f in ["ChapterText.cs", "CheckOptions.cs", "CheckResult.cs", "Finding.cs", "OptionDef.cs", "ProjectData.cs"]]
     + ["Services/" + f for f in ["ProjectLoader.cs", "ChapterSplitter.cs", "ProjectTextCache.cs", "BookCatalog.cs", "SharedFile.cs",
        "Usfm.cs", "PyRegex.cs", "PyText.cs", "Fixes.cs", "CapsIgnore.cs", "FootnoteTokenizer.cs", "StylesheetService.cs",
        "BookNamesService.cs", "ReportRenderer.cs", "ProjectPaths.cs"]], "ProjectChecker"),
]
RES = [("Project_Settings/ProjectSettingsPlugin/Resources/usfm.sty", "ProjectSettings.usfm.sty"),
       ("Marker_Spaces/MarkerSpacesPlugin/Resources/usfm.sty", "MarkerSpaces.usfm.sty"),
       ("Special_Features/SpecialFeaturesPlugin/Resources/features.tsv", "SpecialFeatures.features.tsv"),
       ("Project_Checker/ProjectChecker/Resources/usfm.sty", "ProjectChecker.usfm.sty")]
# Project Checker's Strings.xx.xaml: Framework MSBuild 4 would take Strings.es.xaml for a satellite
# resource (AL.exe), so a target copies them into obj as PcStrings_xx.xaml first, and those are embedded.
PC_STRINGS = ["en", "es", "fr"]
GUIDES = [("UserGuide.rtf", "PublicationReadiness_UserGuide.rtf"),
          ("UserGuide_sp.rtf", "PublicationReadiness_UserGuide_sp.rtf"),
          ("UserGuide_fr.rtf", "PublicationReadiness_UserGuide_fr.rtf")]
MULTI_GUIDES = [("ProjectsGuide.rtf", "PublicationReadinessProjects_UserGuide.rtf"),
                ("ProjectsGuide_sp.rtf", "PublicationReadinessProjects_UserGuide_sp.rtf"),
                ("ProjectsGuide_fr.rtf", "PublicationReadinessProjects_UserGuide_fr.rtf")]


def win(p):
    return p.replace('/', BS)


def own(path_prefix, files):
    """Compile items; path_prefix '' = files in the project's own folder."""
    out = []
    for f in files:
        if path_prefix:
            out.append('    <Compile Include="%s%s">\n      <Link>%s</Link>\n    </Compile>' % (path_prefix, f, f))
        else:
            out.append('    <Compile Include="%s" />' % f)
    return out


def linked(up):
    out = []
    for folder, files, link in LINKED:
        for f in files:
            out.append('    <Compile Include="%s%s%s%s">\n      <Link>%s%s%s</Link>\n    </Compile>' % (up, win(folder), BS, win(f), link, BS, win(f)))
    return out


def pc_strings(up):
    """The copy target and the embedded copies of Project Checker's string tables."""
    src = up + "Project_Checker" + BS + "ProjectChecker" + BS + "Resources" + BS
    items = ['    <EmbeddedResource Include="$(IntermediateOutputPath)PcStrings_%s.xaml">\n      <LogicalName>ProjectChecker.Strings.%s.xaml</LogicalName>\n    </EmbeddedResource>' % (l, l) for l in PC_STRINGS]
    copies = "\n".join('    <Copy SourceFiles="%sStrings.%s.xaml" DestinationFiles="$(IntermediateOutputPath)PcStrings_%s.xaml" SkipUnchangedFiles="true" />' % (src, l, l) for l in PC_STRINGS)
    target = '  <Target Name="CopyPcStrings" BeforeTargets="PrepareForBuild">\n    <MakeDir Directories="$(IntermediateOutputPath)" />\n' + copies + '\n  </Target>\n'
    return items, target


def resources(up, guide_up, guides, guide_folder="plugin"):
    out = ['    <EmbeddedResource Include="%s%s">\n      <LogicalName>%s</LogicalName>\n    </EmbeddedResource>' % (up, win(p), n) for p, n in RES]
    for logical, fn in guides:
        inc = guide_up + guide_folder + BS + fn
        out.append('    <EmbeddedResource Include="%s" Condition="Exists(\'%s\')">\n      <LogicalName>PublicationReadiness.%s</LogicalName>\n    </EmbeddedResource>' % (inc, inc, logical))
    return out


HEAD = '''<?xml version="1.0" encoding="utf-8"?>
<Project ToolsVersion="4.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <Import Project="$(MSBuildExtensionsPath)\\$(MSBuildToolsVersion)\\Microsoft.Common.props"
          Condition="Exists('$(MSBuildExtensionsPath)\\$(MSBuildToolsVersion)\\Microsoft.Common.props')" />
  <!-- Written by tools\\make_projects.py: edit that script, not this file. -->
'''


def plugin_props(guid, assembly):
    return '''  <PropertyGroup>
    <Configuration Condition=" '$(Configuration)' == '' ">Debug</Configuration>
    <Platform Condition=" '$(Platform)' == '' ">AnyCPU</Platform>
    <ProjectGuid>%s</ProjectGuid>
    <OutputType>Library</OutputType>
    <RootNamespace>PublicationReadiness</RootNamespace>
    <AssemblyName>%s</AssemblyName>
    <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>
    <FileAlignment>512</FileAlignment>
    <WarningLevel>4</WarningLevel>
    <Deterministic>true</Deterministic>
    <LangVersion>5</LangVersion>
    <!-- Paratext install folder: the plugin compiles against its PluginInterfaces. -->
    <ParatextInstallDir Condition=" '$(ParatextInstallDir)' == '' ">C:\\Program Files\\Paratext 9\\</ParatextInstallDir>
    <!-- Keeps mscorlib.dll and friends out of bin. -->
    <_FindDependencies>false</_FindDependencies>
  </PropertyGroup>
  <PropertyGroup Condition=" '$(Configuration)|$(Platform)' == 'Debug|AnyCPU' ">
    <PlatformTarget>AnyCPU</PlatformTarget>
    <DebugSymbols>true</DebugSymbols>
    <DebugType>full</DebugType>
    <Optimize>false</Optimize>
    <OutputPath>bin\\Debug\\</OutputPath>
    <DefineConstants>DEBUG;TRACE</DefineConstants>
  </PropertyGroup>
  <PropertyGroup Condition=" '$(Configuration)|$(Platform)' == 'Release|AnyCPU' ">
    <PlatformTarget>AnyCPU</PlatformTarget>
    <DebugType>pdbonly</DebugType>
    <Optimize>true</Optimize>
    <OutputPath>bin\\Release\\</OutputPath>
    <DefineConstants>TRACE</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="mscorlib">
      <Private>False</Private>
    </Reference>
    <Reference Include="System" />
    <Reference Include="System.Core" />
    <Reference Include="System.Drawing" />
    <Reference Include="System.IO.Compression" />
    <Reference Include="System.Windows.Forms" />
    <Reference Include="System.Xml" />
    <Reference Include="netstandard">
      <Private>False</Private>
    </Reference>
    <Reference Include="PluginInterfaces">
      <HintPath>$(ParatextInstallDir)PluginInterfaces.dll</HintPath>
      <Private>False</Private>
    </Reference>
    <Reference Include="CorePluginInterfaces">
      <HintPath>$(ParatextInstallDir)CorePluginInterfaces.dll</HintPath>
      <Private>False</Private>
    </Reference>
  </ItemGroup>
''' % (guid, assembly)


HOST_PROPS = '''  <!-- Test host only: never deployed. -->
  <PropertyGroup>
    <Configuration Condition=" '$(Configuration)' == '' ">Debug</Configuration>
    <Platform Condition=" '$(Platform)' == '' ">AnyCPU</Platform>
    <OutputType>Exe</OutputType>
    <RootNamespace>PublicationReadinessTests</RootNamespace>
    <AssemblyName>PublicationReadinessTestHost</AssemblyName>
    <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>
    <LangVersion>5</LangVersion>
    <OutputPath>bin\\$(Configuration)\\</OutputPath>
    <DebugType>pdbonly</DebugType>
    <PlatformTarget>x64</PlatformTarget>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="System" />
    <Reference Include="System.Core" />
    <Reference Include="System.Drawing" />
    <Reference Include="System.IO.Compression" />
    <Reference Include="System.Windows.Forms" />
    <Reference Include="System.Xml" />
  </ItemGroup>
'''
TAIL = '''  <Import Project="$(MSBuildToolsPath)\\Microsoft.CSharp.targets" />
</Project>
'''


def group(items):
    return "  <ItemGroup>\n" + "\n".join(items) + "\n  </ItemGroup>\n"


up2 = ".." + BS + ".." + BS
up3 = up2 + ".." + BS
one = ".." + BS + "ReadinessPlugin" + BS            # from ProjectsPlugin to ReadinessPlugin
multi_from_host = up2 + "ProjectsPlugin" + BS

plugin = (HEAD + plugin_props("{6B1C2F3A-7D45-4E8B-9C21-5A3E8D9F0B47}", "PublicationReadinessPlugin")
          + group(['    <Compile Include="ReadinessPlugin.cs" />', '    <Compile Include="Properties' + BS + 'AssemblyInfo.cs" />']
                  + own("", OWN + PARATEXT) + linked(up2))
          + group(resources(up2, ".." + BS, GUIDES) + pc_strings(up2)[0]) + pc_strings(up2)[1] + TAIL)
projects = (HEAD + plugin_props("{3E7A9C15-2B64-4D8F-A1C3-9F5B7E2D4A86}", "PublicationReadinessProjectsPlugin")
            + group(['    <Compile Include="ProjectsPlugin.cs" />', '    <Compile Include="Properties' + BS + 'AssemblyInfo.cs" />']
                    + own("", MULTI) + own(one, OWN + PARATEXT) + linked(up2))
            + group(resources(up2, ".." + BS, MULTI_GUIDES, "plugin_projects") + pc_strings(up2)[0]) + pc_strings(up2)[1] + TAIL)
host = (HEAD + HOST_PROPS
        + group(['    <Compile Include="Program.cs" />', '    <Compile Include="VrsFile.cs" />', '    <Compile Include="PtData.cs" />'] + own(up2 + "ReadinessPlugin" + BS, OWN) + own(multi_from_host, MULTI) + linked(up3))
        + group(resources(up3, up2, GUIDES) + pc_strings(up3)[0]) + pc_strings(up3)[1] + TAIL)
kw = dict(encoding="utf-8", newline="\r\n")
open(os.path.join(ROOT, "ReadinessPlugin", "ReadinessPlugin.csproj"), "w", **kw).write(plugin)
open(os.path.join(ROOT, "ProjectsPlugin", "ProjectsPlugin.csproj"), "w", **kw).write(projects)
open(os.path.join(ROOT, "tests", "TestHost", "TestHost.csproj"), "w", **kw).write(host)
print("written")
