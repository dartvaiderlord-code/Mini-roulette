using System;
using System.Collections.Generic;
using UnityEngine;
#if CAROUSEL_PORTABLE
using R = Raylib_cs;
#endif

namespace Carousel
{
    public sealed partial class Club
    {
        bool shop;
        int chosen, seenLoaves;
        float bombTime;
        string victimName = "";
        static readonly (string id,string title,int cost,string description)[] Goods = {
            ("add","Добавить патрон",700,"Занимает случайное свободное место в барабане."),
            ("remove","Убрать патрон",500,"Удаляет случайный патрон. Хотя бы один должен остаться."),
            ("night","ПНВ",2000,"Зелёный фильтр позволяет видеть после поломки люстры."),
            ("helmet","Каска",2000,"Выдерживает одно попадание, в том числе по себе."),
            ("reverse","Карта разворота",1000,"Меняет направление передачи хода."),
            ("vodka","Водка",1000,"У случайного соперника до конца раунда качается прицел."),
            ("coolant","Охлаждающая жидкость",1500,"Ослепляет случайного соперника до конца раунда."),
            ("milk","Ведро молока",1500,"Снимает личную заморозку, слепоту и тошноту."),
            ("book","Тетрадь смерти",4750,"Введите ник живого соперника."),
            ("bomb","Бомба",1700,"Через 40 секунд погибнут все. Попадание ускоряет взрыв."),
            ("all","All in",2000,"Шесть патронов сохраняют позиции до расходования."),
            ("chaos","Ещё больше БЕЗУМИЯ",2500,"Шанс события для всех: 10% → 50% со следующего раунда до конца партии."),
            ("snow","Снежок",900,"До конца раунда случайный соперник теряет возможность наклоняться."),
            ("loaf","Золотой батон",5000,"Немедленная победа и батон в личную коллекцию.")
        };
        static string EventName(string id)
        {
            switch(id)
            {
                case "freeze": return "Заморозка · наклоны отключены";
                case "blind": return "Слепота";
                case "sick": return "Тошнота";
                case "bomb": return "Бомба на столе";
                case "zero": return "Нулевой баланс";
                case "grant": return "Каждому +4500 $";
                case "all": return "Полный барабан";
                case "self": return "Кавказская рулетка · только в себя";
                default: return "";
            }
        }

#if CAROUSEL_PORTABLE
        readonly Dictionary<string,R.Texture2D> icons = new Dictionary<string,R.Texture2D>();
        void DrawShopImage(string id,float x,float y,float w,float h)
        {
            if (!icons.TryGetValue(id,out var icon))
                icons[id] = icon = R.Raylib.LoadTexture(System.IO.Path.Combine(AppContext.BaseDirectory,"Resources","Shop",id+".png"));
            float scale = GUI.matrix.s;
            R.Raylib.DrawTexturePro(icon,new R.Rectangle(0,0,icon.Width,icon.Height),
                new R.Rectangle(x*scale,y*scale,w*scale,h*scale),System.Numerics.Vector2.Zero,0,R.Color.White);
        }
        void ReleaseShopIcons() { foreach(var icon in icons.Values) R.Raylib.UnloadTexture(icon); }
#else
        readonly Dictionary<string,Texture2D> icons = new Dictionary<string,Texture2D>();
        void DrawShopImage(string id,float x,float y,float w,float h)
        {
            if (!icons.TryGetValue(id,out var icon)) icons[id] = icon = Resources.Load<Texture2D>("Shop/"+id);
            GUI.DrawTexture(new Rect(x,y,w,h),icon);
        }
        void ReleaseShopIcons() { icons.Clear(); }
#endif
        void ItemIcon(string id,float x,float y,float size) => DrawShopImage(id,x,y,size,size);

        void WalletHUD()
        {
            var seat=table.Find(me);
            Fill(22,height-67,204,47,Dark);
            Label(36,height-65,115,42,"$"+seat.cash,26,Gold,true);
            Label(146,height-65,85,42,PlayControls.Name(keys[5])+" · магазин",14,Paper);
            string status=(seat.helmet ? "Каска   " : "")+(seat.night ? "ПНВ   " : "")+
                (seat.blind ? "Слепота   " : "")+(seat.sick ? "Тошнота   " : "")+(seat.frozen ? "Заморозка" : "");
            Label(30,height-105,500,32,status,17,Paper,true);
        }

        void RoundHUD()
        {
            string title = EventName(table.global);
            if (table.boosted) title += "   Шанс событий 50%";
            if (table.reverse) title += "   ‹ Обратный ход";
            if (table.bombEnd>0) title += "   Таймер  "+Math.Max(0,(int)Math.Ceiling(bombTime-Time.realtimeSinceStartup))+" с";
            if (title.Length>0)
            {
                Fill((width-490)/2,20,490,40,Dark);
                Label((width-490)/2,20,490,40,title.Trim(),19,Gold,true,TextAnchor.MiddleCenter);
            }
        }
        void ShopUI()
        {
            float x=(width-760)/2,y=(height-664)/2;
            Panel(x,y,760,664);
            Fill(x+2,y+2,756,55,Sea);
            Label(x+22,y+5,330,45,"Магазин",28,Paper,true);
            Label(x+460,y+5,274,45,"$"+table.Find(me).cash,25,Paper,true,TextAnchor.MiddleRight);
            Fill(x+20,y+120,720,1,0xC4BCA5);
            for(int i=0;i<Goods.Length;i++)
            {
                var item=Goods[i];
                bool loaf=item.id=="loaf";
                float left=x+20+(loaf?0:(i%2)*364);
                float top=y+(i<2?68:loaf?411:133+((i-2)/2)*45);
                float w=loaf?720:356, h=loaf?68:39;
                int tint=loaf?(chosen==i?0x966823:0x79542A):(chosen==i?Sea:Dark);
                if(Button(left,top,w,h,"",tint)) chosen=i;
                ItemIcon(item.id,left+6,top,loaf?68:39);
                Label(left+(loaf?88:52),top,w-150,h,item.title,loaf?25:17,loaf?0xFFDB84:Paper,true);
                Label(left+w-100,top,87,h,"$"+item.cost,loaf?21:16,Gold,true,TextAnchor.MiddleRight);
            }
            var pick=Goods[chosen];
            Label(x+22,y+485,710,35,pick.description,18);
            if(pick.id=="book") victimName=Input(x+22,y+524,350,victimName,16);
            Label(x+22,y+565,715,30,notice,16,Vermilion);
            if(Button(x+20,y+603,200,43,"Закрыть",Muted)) shop=false;
            if(Button(x+454,y+603,285,43,"Купить за $"+pick.cost,Sea,!pending && table.Find(me).cash>=pick.cost && !(pick.id=="chaos" && table.boosted)))
            {
                pending=true;
                link.Send(new Command {type="buy", mode=pick.id, name=victimName, revision=table.revision});
            }
        }
    }
}
