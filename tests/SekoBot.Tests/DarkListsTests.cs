using System.Drawing;
using System.Windows.Forms;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class DarkListsTests
{
    [Fact]
    public void A_click_on_the_drawn_tick_box_is_one_on_the_lists_own()
    {
        OnSta(() =>
        {
            using var form = new Form { ClientSize = new Size(300, 200) };
            var list = new ListView { Bounds = new Rectangle(0, 0, 300, 200), View = View.Details, CheckBoxes = true, FullRowSelect = true };
            list.Columns.Add("Ad", 280);
            list.Items.Add("bir");
            list.Items.Add("iki");
            form.Controls.Add(list);
            _ = form.Handle;
            Fx.Polish(form);
            _ = list.Handle;
            Assert.True(list.OwnerDraw);
            var line = list.Items[1].Bounds;
            int size = (int)MathF.Round(list.Font.Height * 0.95f);
            Assert.True(line.Height > size); // room for it
            var hit = list.HitTest(line.X + 4 + size / 2, line.Y + line.Height / 2);
            Assert.Equal(list.Items[1], hit.Item);
            Assert.Equal(ListViewHitTestLocations.StateImage, hit.Location);
        });
    }

    [Fact]
    public void A_list_its_page_draws_is_left_alone()
    {
        OnSta(() =>
        {
            using var list = new ListView { View = View.Details, OwnerDraw = true, BorderStyle = BorderStyle.FixedSingle };
            DarkLists.View(list);
            Assert.Equal(BorderStyle.FixedSingle, list.BorderStyle);
            Assert.Null(list.SmallImageList);
        });
    }

    private static void OnSta(Action work)
    {
        Exception? bad = null;
        var thread = new Thread(() => { try { work(); } catch (Exception ex) { bad = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(bad);
    }
}
