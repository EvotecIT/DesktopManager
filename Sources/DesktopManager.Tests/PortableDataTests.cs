#if NET8_0_OR_GREATER
using System.IO;
using DesktopManager.App.Core;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests where portable and installed copies keep their settings.
/// </summary>
public class PortableDataTests {
    [TestMethod]
    public void Find_OnlyMarkedCopiesUseTheirOwnFolder() {
        string root = Directory.CreateTempSubdirectory("DesktopManagerPortable").FullName;
        try {
            Assert.IsNull(PortableData.Find(root));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "Data")));

            File.WriteAllText(Path.Combine(root, PortableData.MarkerFileName), string.Empty);
            string? data = PortableData.Find(root);

            Assert.AreEqual(Path.Combine(root, "Data"), data);
            Assert.IsTrue(PortableData.IsDataDirectory(root, data + Path.DirectorySeparatorChar));
            Assert.IsFalse(PortableData.IsDataDirectory(root, root));
            Assert.AreEqual(0, Directory.GetFileSystemEntries(data!).Length);
        } finally {
            Directory.Delete(root, recursive: true);
        }
    }
}
#endif
