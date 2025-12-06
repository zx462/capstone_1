using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using System.Collections;

public class DetailViewController : MonoBehaviour
{
    [Header("UI 연결")]
    public RawImage detailImage;
    public TMP_Text titleText;
    public TMP_Text colorText;
    public TMP_Text userNameText;     // ★ [추가] 등록자 이름 표시
    public TMP_Text dateText;
    [Header("설명 관련 UI (수정 기능)")]
    public TMP_Text descText;           // [보기 모드] 설명 텍스트
    public TMP_InputField descInput;    // [수정 모드] 설명 입력창
    public GameObject normalButtonGroup; // [수정/삭제/닫기] 버튼들 묶음
    public GameObject editButtonGroup;   // [저장/취소] 버튼들 묶음
    public GameObject editButton;        // ★ [추가] 수정 버튼 (개별)
    public GameObject deleteButton;      // ★ [추가] 삭제 버튼 (개별)

    [Header("삭제 팝업")]
    public GameObject deletePopup;      // 삭제 확인 팝업창

    [Header("매니저 연결")]
    public ServerConnector server;      // 서버 통신용 (Managers 연결)
    public UIManager uiManager;         // 메인 복귀용 (UIManager 연결)

    private string baseUrl = "https://fusiform-immemorially-randell.ngrok-free.dev"; // 서버 주소

    // 현재 표시 중인 분실물 정보 저장
    private ObjectItem currentItem;

    // 데이터 세팅 (UIManager에서 호출)
    public void SetData(ObjectItem item)
    {
        currentItem = item; // ID 등을 쓰기 위해 저장

        // 텍스트 채우기
        titleText.text = item.object_label;
        dateText.text = item.created_at;

        // ★ [추가] 등록자 이름 표시
        if (userNameText != null)
        {
            if (!string.IsNullOrEmpty(item.user_name))
                userNameText.text = item.user_name;
            else
                userNameText.text = "알 수 없음";
        }

        // 설명
        if (!string.IsNullOrEmpty(item.description))
            descText.text = item.description;
        else
            descText.text = "상세 설명이 없습니다.";

        // 색상
        if (item.object_colors != null && item.object_colors.Count > 0)
            colorText.text = string.Join(", ", item.object_colors);
        else
            colorText.text = "정보 없음";

        // 이미지
        if (!string.IsNullOrEmpty(item.image_path))
            StartCoroutine(DownloadImage(item.image_path));

        // ★ [추가] 현재 유저와 등록자가 같은지 확인해서 수정/삭제 버튼 표시 여부 결정
        bool isOwner = (item.user_name == ServerConnector.CurrentUserName);
        if (editButton != null) editButton.SetActive(isOwner);
        if (deleteButton != null) deleteButton.SetActive(isOwner);

        // 초기 상태: 보기 모드
        SetEditMode(false);
        if(deletePopup != null) deletePopup.SetActive(false);
    }

    // =================================================================
    // ★ [수정 기능]
    // =================================================================
    
    // [수정] 버튼 눌렀을 때
    public void OnClickEdit()
    {
        // 입력창에 현재 설명 텍스트를 옮겨적고 수정 모드 진입
        descInput.text = currentItem.description; 
        SetEditMode(true);
    }

    // [저장] 버튼 눌렀을 때
    public void OnClickSave()
    {
        string newDesc = descInput.text;

        // 서버에 PUT 요청
        StartCoroutine(server.UpdateObject(currentItem.id, newDesc, (isSuccess) => 
        {
            if (isSuccess)
            {
                // 성공하면 데이터 갱신하고 보기 모드로 복귀
                currentItem.description = newDesc;
                descText.text = newDesc;
                SetEditMode(false);
                Debug.Log("수정 완료!");
            }
        }));
    }

    // [취소] 버튼 눌렀을 때
    public void OnClickCancelEdit()
    {
        SetEditMode(false); // 그냥 보기 모드로 돌아감
    }

    // 모드 전환 함수 (UI 껐다 켰다)
    void SetEditMode(bool isEdit)
    {
        // 보기 모드 요소들
        descText.gameObject.SetActive(!isEdit);
        normalButtonGroup.SetActive(!isEdit);

        // 수정 모드 요소들
        descInput.gameObject.SetActive(isEdit);
        editButtonGroup.SetActive(isEdit);
    }

    // =================================================================
    // ★ [삭제 기능]
    // =================================================================

    // [삭제] 버튼 눌렀을 때 -> 팝업 띄움
    public void OnClickDelete()
    {
        deletePopup.SetActive(true);
    }

    // 팝업 안의 [네(확인)] 버튼 눌렀을 때 -> 진짜 삭제 (visibility를 "deleted"로 변경)
    public void OnClickConfirmDelete()
    {
        // ★ [수정] DeleteObject 대신 UpdateVisibility를 사용해서 visibility를 "deleted"로 변경
        StartCoroutine(server.UpdateVisibility(currentItem.id, "deleted", (isSuccess) =>
        {
            if (isSuccess)
            {
                Debug.Log("삭제 완료 (visibility -> deleted). 메인으로 이동합니다.");
                deletePopup.SetActive(false);

                // 메인 리스트 새로고침이 필요하므로, 메인으로 갔을 때 갱신되도록 처리
                // (MainListController의 OnEnable에서 RefreshList를 하므로 그냥 가도 됨)
                uiManager.BackToMain();
            }
        }));
    }

    // 팝업 안의 [아니오(취소)] 버튼 눌렀을 때
    public void OnClickCancelDelete()
    {
        deletePopup.SetActive(false);
    }

    IEnumerator DownloadImage(string partialUrl)
    {
        string fullUrl = baseUrl + partialUrl;

        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(fullUrl))
        {
            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                Texture2D texture = DownloadHandlerTexture.GetContent(request);
                detailImage.texture = texture;

                // ★ 비율 유지하며 표시
                AdjustImageAspectRatio(detailImage, texture.width, texture.height);
            }
        }
    }

    // ★ 이미지 비율 유지 함수 (부모 영역 최대한 채우기)
    void AdjustImageAspectRatio(RawImage image, float imageWidth, float imageHeight)
    {
        RectTransform rect = image.GetComponent<RectTransform>();
        RectTransform parent = rect.parent as RectTransform;

        if (parent == null) return;

        float imageRatio = imageWidth / imageHeight;
        float parentRatio = parent.rect.width / parent.rect.height;

        // ★ Fill 방식: 부모 영역을 최대한 채우면서 비율 유지
        // (잘리는 부분 없이 부모의 가로 또는 세로 중 더 큰 쪽에 맞춤)
        if (imageRatio > parentRatio)
        {
            // 이미지가 더 넓음 - 세로를 부모에 맞추고 가로는 비율에 따라
            float height = parent.rect.height;
            float width = height * imageRatio;
            rect.sizeDelta = new Vector2(width, height);
        }
        else
        {
            // 이미지가 더 좁음 - 가로를 부모에 맞추고 세로는 비율에 따라
            float width = parent.rect.width;
            float height = width / imageRatio;
            rect.sizeDelta = new Vector2(width, height);
        }
    }

    // ARNavButton 클릭 시 SampleScene으로 이동
    public void OnARNavButtonClick()
    {
        // 분실물 위치 정보를 저장하고 씬 전환
        if (currentItem != null)
        {
            // 위치 + ID + 이름을 함께 전달 (회수 시 사용)
            NavigationData.SetTargetPosition(
                currentItem.anchor_x,
                currentItem.anchor_y,
                currentItem.anchor_z,
                currentItem.id,
                currentItem.object_label
            );
            Debug.Log($"[DetailView] 분실물 '{currentItem.object_label}' (ID: {currentItem.id}) 위치로 안내 시작");
        }

        SceneManager.LoadScene("SampleScene");
    }
}