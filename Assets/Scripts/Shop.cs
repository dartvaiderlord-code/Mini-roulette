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
            ("night","Ночное видение",2000,"Зелёный фильтр позволяет видеть после поломки люстры."),
            ("helmet","Каска",2000,"Выдерживает одно попадание, в том числе по себе."),
            ("reverse","Карта разворота",1000,"Меняет направление передачи хода."),
            ("vodka","Водка",1000,"У случайного соперника до конца раунда качается прицел."),
            ("coolant","Охлаждающая жидкость",1500,"Ослепляет случайного соперника до конца раунда."),
            ("milk","Ведро молока",1500,"Снимает слепоту и тошноту."),
            ("book","Тетрадь смерти",4750,"Введите ник живого соперника."),
            ("bomb","Бомба",1700,"Через 40 секунд погибнут все. Попадание ускоряет взрыв."),
            ("add","Добавить патрон",500,"Занимает ближайшее свободное место в барабане."),
            ("remove","Убрать патрон",500,"Удаляет ближайший патрон. Хотя бы один должен остаться."),
            ("all","All in",2000,"Шесть патронов сохраняют позиции до расходования."),
            ("loaf","Золотой батон",5000,"Немедленная победа и батон в личную коллекцию."),
            ("chaos","Ещё больше БЕЗУМИЯ",2500,"Шанс события для всех: 10% → 15% со следующего раунда до конца партии.")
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
        void ItemIcon(string id,float x,float y,float size)
        {
            if (!icons.TryGetValue(id,out var icon))
                icons[id] = icon = R.Raylib.LoadTexture(System.IO.Path.Combine(AppContext.BaseDirectory,"Resources","Shop",id+".png"));
            float scale = GUI.matrix.s;
            R.Raylib.DrawTexturePro(icon,new R.Rectangle(0,0,icon.Width,icon.Height),
                new R.Rectangle(x*scale,y*scale,size*scale,size*scale),System.Numerics.Vector2.Zero,0,R.Color.White);
        }
        void ReleaseShopIcons() { foreach(var icon in icons.Values) R.Raylib.UnloadTexture(icon); }
#else
        readonly Dictionary<string,Texture2D> icons = new Dictionary<string,Texture2D>();
        void ItemIcon(string id,float x,float y,float size)
        {
            if (!icons.TryGetValue(id,out var icon)) icons[id] = icon = Resources.Load<Texture2D>("Shop/"+id);
            GUI.DrawTexture(new Rect(x,y,size,size),icon);
        }
        void ReleaseShopIcons() { icons.Clear(); }
#endif
        void WalletHUD()
        {
            var seat=table.Find(me);
            Fill(22,height-67,204,47,Dark);
            Label(36,height-65,115,42,"$"+seat.cash,26,Gold,true);
            Label(146,height-65,85,42,"B · магазин",14,Paper);
            string status=(seat.helmet ? "Каска   " : "")+(seat.night ? "ПНВ   " : "")+
                (seat.blind ? "Слепота   " : "")+(seat.sick ? "Тошнота" : "");
            Label(30,height-105,500,32,status,17,Paper,true);
        }

        void RoundHUD()
        {
            string title = EventName(table.global);
            if (table.boosted) title += "   Шанс событий 15%";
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
            float x=(width-760)/2,y=(height-632)/2;
            Panel(x,y,760,632);
            Fill(x+2,y+2,756,59,Sea);
            Label(x+22,y+8,330,45,"Магазин",28,Paper,true);
            Label(x+460,y+8,274,45,"$"+table.Find(me).cash,25,Paper,true,TextAnchor.MiddleRight);
            for(int i=0;i<Goods.Length;i++)
            {
                var item=Goods[i];
                float left=x+19+(i%2)*365, top=y+76+(i/2)*51;
                if(Button(left,top,355,45,"",chosen==i?Sea:Dark)) chosen=i;
                ItemIcon(item.id,left+7,top+2,40);
                Label(left+55,top,208,45,item.title,17,Paper,true);
                Label(left+256,top,87,45,"$"+item.cost,16,Gold,true,TextAnchor.MiddleRight);
            }
            var pick=Goods[chosen];
            Label(x+22,y+449,710,35,pick.description,18);
            if(pick.id=="book") victimName=Input(x+22,y+490,350,victimName,16);
            Label(x+22,y+534,715,30,notice,16,Vermilion);
            if(Button(x+20,y+571,200,43,"Закрыть",Muted)) shop=false;
            if(Button(x+454,y+571,285,43,"Купить за $"+pick.cost,Sea,!pending && table.Find(me).cash>=pick.cost && !(pick.id=="chaos" && table.boosted)))
            {
                pending=true;
                link.Send(new Command {type="buy", mode=pick.id, name=victimName, revision=table.revision});
            }
        }
    }
}
