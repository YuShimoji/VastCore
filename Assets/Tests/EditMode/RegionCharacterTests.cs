using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Vastcore.RegionMap.Characters;
using Vastcore.RegionMap.Editor;
using Object = UnityEngine.Object;

namespace Vastcore.Tests.EditMode
{
    /// <summary>共通の体・部品・設定のデータと、組み立て・保存の食い違いを見つける。</summary>
    public class RegionCharacterTests
    {
        private const string Folder = "Assets/Resources";
        private static readonly string[] Ids = { "surveyor", "windreader", "courier" };
        private GameObject _root;
        private string _temporary;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Character tests");
            _temporary = Path.Combine(Path.GetTempPath(), "vastcore-characters-" + Guid.NewGuid().ToString("N"));
            foreach (string sub in new[] { CharacterLibrary.PartsFolder, CharacterLibrary.RecipesFolder })
            {
                Directory.CreateDirectory(Path.Combine(_temporary, sub));
                foreach (string file in Directory.GetFiles(Path.Combine(Folder, sub), "*.json"))
                    File.Copy(file, Path.Combine(_temporary, sub, Path.GetFileName(file)));
            }
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Directory.Delete(_temporary, true);
        }

        [TestCaseSource(nameof(Ids))]
        public void Recipe_BuildsAFiniteBodyOfTheChosenHeight(string id)
        {
            var library = CharacterLibrary.FromResources();
            var recipe = library.Recipes[id];
            var rig = CharacterBuilder.Build(library, recipe, _root.transform);
            var mesh = rig.Renderer.sharedMesh;
            var vertices = mesh.vertices;
            Assert.That(vertices.All(v => !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x + v.y + v.z)), "座標に数でない値がある");
            Assert.That(vertices.Min(v => v.y), Is.InRange(-0.03f, 0.03f), "靴の底が地面に合っていない");
            Assert.That(vertices.Max(v => v.y), Is.InRange(recipe.body.height * 0.98f, recipe.body.height * 1.12f), "背丈が設定と合わない");
            Assert.That(mesh.boneWeights.All(w => Mathf.Abs(w.weight0 + w.weight1 + w.weight2 + w.weight3 - 1f) < 0.001f), "重みの合計が 1 でない");
            Assert.That(rig.TriangleCount, Is.LessThan(90000));
        }

        [TestCaseSource(nameof(Ids))]
        public void Walking_MovesTheLegsAndKeepsSwayFinite(string id)
        {
            var library = CharacterLibrary.FromResources();
            var rig = CharacterBuilder.Build(library, library.Recipes[id], _root.transform);
            float least = float.MaxValue, most = float.MinValue;
            for (int i = 0; i < 180; i++)
            {
                _root.transform.position += Vector3.forward * (7.5f / 60f);
                // 原点の移動が途中で入っても壊れない
                if (i == 90) _root.transform.position -= Vector3.forward * 500f;
                rig.Advance(1f / 60f, 7.5f, true, false);
                float ahead = rig.Bone("FootL").position.z - rig.Bone("Hips").position.z;
                least = Mathf.Min(least, ahead);
                most = Mathf.Max(most, ahead);
            }
            Assert.That(most - least, Is.GreaterThan(0.35f), "足が前後に動いていない");
            foreach (var bone in rig.Renderer.bones)
                Assert.That((bone.position - _root.transform.position).magnitude, Is.LessThan(2.5f), bone.name + " が体から離れた");
        }

        [Test]
        public void EveryPart_BuildsAloneOnTheCommonBody()
        {
            var library = CharacterLibrary.FromResources();
            foreach (var part in library.Parts.Values.Where(p => p.id != CharacterLibrary.BodyPart))
            {
                var recipe = new CharacterRecipe { id = "alone" };
                recipe.parts[part.slot] = new CharacterPartUse { part = part.id, width = 1.2f, length = 0.85f };
                Assert.DoesNotThrow(() => Object.DestroyImmediate(CharacterBuilder.Build(library, recipe, _root.transform).gameObject), part.id);
            }
        }

        [Test]
        public void ColorOverrides_NameAColorOfTheirPart()
        {
            var library = CharacterLibrary.FromResources();
            foreach (var recipe in library.Recipes.Values)
            {
                var known = library.Resolve(recipe).SelectMany(r => r.part.colors.Select(c => r.slot + "." + c.key)).ToArray();
                Assert.That(recipe.colors.Keys, Is.SubsetOf(known), recipe.id);
                Assert.That(recipe.colors.Values.All(v => CharacterColors.TryParse(v, out _)), recipe.id);
            }
        }

        [Test]
        public void Studio_AssemblesSavesAndReopensWithoutTouchingTheSource()
        {
            var session = new CharacterStudioSession(_temporary);
            session.Select("surveyor");
            string source = File.ReadAllText(session.PathOf("surveyor"));
            session.Duplicate("mixed", "まぜた姿");
            Assert.That(session.Dirty && session.IsNew);
            session.Edit(r => r.parts["hair"] = new CharacterPartUse { part = "hair_long_braid" });
            session.Edit(r => r.colors["body.eye"] = "#123456");
            session.Edit(r => r.body.height = 1.72f);
            session.Save();
            Assert.That(session.Dirty, Is.False);

            var again = new CharacterStudioSession(_temporary);
            again.Select("mixed");
            Assert.That(again.Current.parts["hair"].part, Is.EqualTo("hair_long_braid"));
            Assert.That(again.Current.colors["body.eye"], Is.EqualTo("#123456"));
            Assert.That(again.Current.body.height, Is.EqualTo(1.72f));
            again.Edit(r => r.parts["hair"].length = 0.9f);
            again.Save();
            Assert.That(new CharacterStudioSession(_temporary).Library.Recipes["mixed"].parts["hair"].length, Is.EqualTo(0.9f));
            Assert.That(File.ReadAllText(session.PathOf("surveyor")), Is.EqualTo(source));
        }

        [Test]
        public void Studio_UndoGroupsADragAndDiscardReturnsToTheFile()
        {
            var session = new CharacterStudioSession(_temporary);
            session.Select("courier");
            float before = session.Current.body.height;
            for (int i = 1; i <= 5; i++) { int step = i; session.Edit(r => r.body.height = before + 0.01f * step, "height"); }
            session.EndGroup();
            session.Edit(r => r.body.head = 1.1f, "head");
            session.Undo();
            Assert.That(session.Current.body.height, Is.EqualTo(before + 0.05f).Within(1e-4f));
            session.Undo();
            Assert.That(session.Current.body.height, Is.EqualTo(before));
            Assert.That(session.Dirty, Is.False);
            session.Edit(r => r.parts.Remove("hair"));
            session.Discard();
            Assert.That(session.Current.parts.ContainsKey("hair") && !session.Dirty);
        }

        [Test]
        public void Studio_RefusesToOverwriteAnOutsideChangeOrAUsedId()
        {
            var session = new CharacterStudioSession(_temporary);
            session.Select("courier");
            Assert.Throws<ArgumentException>(() => session.Duplicate("surveyor", "x"));
            Assert.Throws<ArgumentException>(() => session.Duplicate("../x", "x"));
            session.Edit(r => r.body.height = 1.7f);
            var outside = CharacterRecipe.FromJson(File.ReadAllText(session.PathOf("courier")));
            outside.label = "外で変えた";
            File.WriteAllText(session.PathOf("courier"), outside.ToJson());
            Assert.Throws<IOException>(() => session.Save());
        }

        [Test]
        public void BrokenData_NamesThePartAtFault()
        {
            string path = Path.Combine(_temporary, CharacterLibrary.PartsFolder, "hair_bob_cut.json");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"slot\": \"hair\"", "\"slot\": \"tail\""));
            var error = Assert.Throws<FormatException>(() => CharacterLibrary.FromFolder(_temporary));
            Assert.That(error.Message, Does.Contain("hair_bob_cut"));
        }
    }
}
